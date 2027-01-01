#include "snapshot.h"

static int16_t read_temperature(const uint8_t *data)
{
    uint16_t value = data[0] | ((uint16_t)data[1] << 8);
    return value <= INT16_MAX ? (int16_t)value : (int16_t)((int32_t)value - 65536);
}

bool snapshot_decode(const uint8_t *data, size_t length, thermal_snapshot_t *snapshot)
{
    if (length != SNAPSHOT_SIZE || data[0] != 1 || (data[1] != 1 && data[1] != 2)) {
        return false;
    }
    if (data[2] > HEAT_CRITICAL && data[2] != HEAT_UNKNOWN) {
        return false;
    }
    *snapshot = (thermal_snapshot_t){
        .host = data[1],
        .heat = data[2],
        .cpu_tenths = read_temperature(data + 3),
        .gpu_tenths = read_temperature(data + 5),
    };
    return true;
}
