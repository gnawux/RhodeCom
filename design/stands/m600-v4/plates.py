"""Rebuild the black PLA+ plates and console variants, then test-slice them.
Requires OrcaSlicer 2.5.4. Set ORCA to override its macOS executable path.
"""
from pathlib import Path
from tempfile import TemporaryDirectory
from zipfile import ZipFile, ZIP_DEFLATED
from itertools import combinations
import json
import os
import re
import subprocess
import xml.etree.ElementTree as ET

import numpy as np
import trimesh

ROOT = Path(__file__).resolve().parent
ORCA = os.environ.get('ORCA', '/Applications/OrcaSlicer.app/Contents/MacOS/OrcaSlicer')
PROFILE = 'Metadata/project_settings.config'
MODEL = '3D/3dmodel.model'
# Centres of the bounding boxes, mm from the lower left of a 230 x 230 bed.
CONSOLE = [('J-console-x1',115,157), ('L-cover-x1',142,58),
           ('test-socket',72,75), ('test-key',72,39)]
# Each entry specifies the layout, normal layer height and top/bottom layer count.
PLATES = {
    '00+03-Console-Fit-black-0.16mm': (CONSOLE, '0.16', '7'),
    '01-TwinPosts-black': ([('F-frame-x2',115,69), ('F-frame-x2',115,161)], '0.2', '5'),
    '02-Beams-black': ([('G-beam-x2',115,92), ('G-beam-x2',115,138)], '0.2', '5'),
    '00+03-Console-Fit-black': (CONSOLE, '0.2', '5'),
    '00+03-Console-Fit-black-0.12mm': (CONSOLE, '0.12', '9'),
}

def run(folder, *args):
    subprocess.run([ORCA, '--orient', '0', '--outputdir', folder, *args],
                   cwd=folder, check=True)

def position(xml, layout):
    paths = re.findall(r'p:path="/3D/Objects/([^"]+)"', xml)
    assert len(paths) == len(layout)
    entries = iter(zip(paths, layout))
    def place(match):
        path, (name,x,y) = next(entries)
        assert path.startswith(name+'.stl')
        mesh = trimesh.load_mesh(ROOT/'stl'/(name+'.stl'))
        cx,cy,_ = mesh.bounds.mean(axis=0)
        return match[1] + f'1 0 0 0 1 0 0 0 1 {x-cx} {y-cy} 0"'
    xml,n = re.subn(r'(<item [^>]*transform=")[^"]+"', place, xml)
    assert n == len(layout)
    return xml.encode()

def translation(node):
    matrix = np.fromstring(node.get('transform'),sep=' ')
    assert np.allclose(matrix[:9],np.eye(3).ravel())
    return matrix[9:]

def verify(project, layout, layer_height, shell_layers):
    boxes = []
    with ZipFile(project) as z:
        cfg = json.loads(z.read(PROFILE))
        assert cfg['printer_settings_id'] == 'Elegoo Neptune 4 Pro 0.4 nozzle'
        assert cfg['filament_colour'] == ['#171717'] and cfg['enable_support']=='0'
        assert cfg['wall_loops']=='5' and cfg['sparse_infill_density']=='30%'
        assert cfg['sparse_infill_pattern']=='gyroid'
        assert float(cfg['layer_height']) == float(layer_height)
        assert float(cfg['initial_layer_print_height']) == 0.2
        assert cfg['top_shell_layers'] == cfg['bottom_shell_layers'] == shell_layers
        model = ET.fromstring(z.read(MODEL))
        items = model.findall('.//{*}item')
        assert len(items) == len(layout)
        for item,(name,x,y) in zip(items,layout):
            component = model.find(".//{*}object[@id='%s']/{*}components/{*}component" % item.get('objectid'))
            path = next(v for k,v in component.attrib.items() if k.endswith('}path'))
            assert Path(path).name.startswith(name+'.stl')
            obj = ET.fromstring(z.read(path.lstrip('/')))
            vertices = np.array([[float(v.get(c)) for c in 'xyz'] for v in obj.findall('.//{*}vertex')])
            faces = [[int(t.get(k)) for k in ('v1','v2','v3')] for t in obj.findall('.//{*}triangle')]
            mesh = trimesh.Trimesh(vertices + translation(item) + translation(component), faces)
            src = trimesh.load_mesh(ROOT/'stl'/(name+'.stl'))
            assert mesh.is_volume and len(faces) == len(src.faces)
            assert np.isclose(mesh.volume,src.volume,rtol=1e-5)
            assert np.allclose(mesh.extents,src.extents,atol=.001)
            assert np.allclose(mesh.bounds.mean(axis=0)[:2],(x,y),atol=.001)
            assert abs(mesh.bounds[0,2]) < .001
            boxes.append(mesh.bounds[:,:2])
    gap = min(np.max(np.maximum(a[0]-b[1], b[0]-a[1])) for a,b in combinations(boxes,2))
    edge = min(min(b[0].min(),230-b[1].max()) for b in boxes)
    assert gap >= 9.99 and edge >= 15
    print(f'{project.name}: {len(layout)} bodies, gap >= {gap:.2f}, edge >= {edge:.2f} mm')

def build(tmp, stem, layout, layer_height, shell_layers, base_profile):
    folder = tmp/stem
    folder.mkdir()
    profile = dict(base_profile,
                   layer_height=layer_height,
                   top_shell_layers=shell_layers,
                   bottom_shell_layers=shell_layers,
                   print_settings_id=f'{float(layer_height):.2f}mm Rhodeus M600 @Elegoo N4Pro 0.4 nozzle')
    run(folder, '--arrange','1','--export-3mf','base.3mf',
        *(ROOT/'stl'/(name+'.stl') for name,_,_ in layout))
    with ZipFile(folder/'base.3mf') as src, ZipFile(folder/'layout.3mf','w',ZIP_DEFLATED) as dst:
        for key in src.namelist():
            if key.endswith('.png'):  # regenerate all preview images after rearrangement
                continue
            data = src.read(key)
            if key == MODEL:
                data = position(data.decode(),layout)
            elif key == PROFILE:
                data = json.dumps(profile).encode()
            dst.writestr(key,data)
    project = folder/(stem+'.3mf')
    run(folder,'--arrange','0','--export-3mf',project.name,folder/'layout.3mf')
    verify(project, layout, layer_height, shell_layers)
    run(folder,'--arrange','0','--slice','0',project)
    gcode = (folder/'plate_1.gcode').read_text()
    assert f'; layer_height = {layer_height}\n' in gcode
    assert '; enable_support = 0\n' in gcode
    assert gcode.count('EXCLUDE_OBJECT_DEFINE NAME=') == len(layout)
    for name,_,_ in layout:
        assert 'EXCLUDE_OBJECT_DEFINE NAME='+name+'.stl' in gcode
    assert all(cmd in gcode for cmd in ['M109 S220','M104 S215','M190 S60','M140 S55'])
    for line in gcode.splitlines():
        if line.startswith(('; filament used [g]', '; estimated printing time','; total layer number')):
            print(line)
    return project

if __name__ == '__main__':
    # Preserve the calibrated machine and filament settings from the supplied beam project.
    with ZipFile(ROOT/'orca'/'02-Beams-black.3mf') as project:
        profile = json.loads(project.read(PROFILE))
    with TemporaryDirectory() as temp:
        projects = [build(Path(temp), stem, *settings, profile) for stem,settings in PLATES.items()]
        for project in projects:
            (ROOT/'orca'/project.name).write_bytes(project.read_bytes())
