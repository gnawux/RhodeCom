#include "aquarium.h"

#include <math.h>
#include <string.h>
#include "bsp/esp-bsp.h"
#include "esp_check.h"
#include "esp_log.h"
#include "esp_timer.h"
#include "freertos/FreeRTOS.h"
#include "freertos/queue.h"
#include "sdkconfig.h"

#ifdef CONFIG_RHODEUS_USB_AUDIO
#include "esp_system.h"
#include "usb_audio.h"
#define STATUS_BOTTOM_MARGIN 74
#else
#define STATUS_BOTTOM_MARGIN 46
#endif

enum {
    SCREEN_WIDTH = 466,
    POND_WIDTH = 233,
    FISH_WIDTH = 224,
    FISH_HEIGHT = 122,
    TAIL_POSES = 3,
    FISH_FRAMES = 2 * TAIL_POSES,
    POND_BYTES = 2 * POND_WIDTH * POND_WIDTH,
    FISH_BYTES = 3 * FISH_WIDTH * FISH_HEIGHT,
    FRAME_MS = 50,
    STALE_US = 10000000,
};

typedef enum {
    SCENE_NORMAL,
    SCENE_WARM,
    SCENE_SERIOUS,
    SCENE_CRITICAL,
    SCENE_QUIET,
    SCENE_COUNT,
} scene_t;

typedef struct {
    const char *status;
    uint32_t color;
    float speed;
    float travel;
    float stress;
} palette_t;

static const palette_t palettes[] = {
    [SCENE_NORMAL] = { "NORMAL", 0x9be9c3, .72f, 28, 0 },
    [SCENE_WARM] = { "WARM", 0xffe0a2, 1.12f, 34, .30f },
    [SCENE_SERIOUS] = { "SERIOUS", 0xffc0a2, 1.62f, 42, .65f },
    [SCENE_CRITICAL] = { "CRITICAL", 0xff9e93, 2.18f, 49, 1 },
    [SCENE_QUIET] = { "WAITING FOR MAC", 0xc5d4d5, .14f, 5, 0 },
};

extern const uint8_t ponds_start[] asm("_binary_ponds_rgb565_start");
extern const uint8_t ponds_end[] asm("_binary_ponds_rgb565_end");
extern const uint8_t fish_start[] asm("_binary_fish_rgb565a8_start");
extern const uint8_t fish_end[] asm("_binary_fish_rgb565a8_end");

typedef struct {
    thermal_snapshot_t value;
    int64_t received_at;
} timed_snapshot_t;

static QueueHandle_t updates;
static timed_snapshot_t latest;
static lv_image_dsc_t ponds[SCENE_COUNT];
static lv_image_dsc_t fish_frames[FISH_FRAMES];
static lv_obj_t *pond;
static lv_obj_t *fish;
static lv_obj_t *host_label;
static lv_obj_t *cpu_label;
static lv_obj_t *gpu_label;
static lv_obj_t *status_label;
static lv_obj_t *status_dot;
#ifdef CONFIG_RHODEUS_USB_AUDIO
static lv_obj_t *usb_audio_label;
#endif
static scene_t scene;
static int fish_frame = -1;
static bool expired;
static float swim_time;
static float phase = .8f;
static float tail_phase = 8.8f;
static float direction = 1;
static int64_t frame_at;

static lv_image_dsc_t bitmap(const uint8_t *data, uint32_t bytes, uint16_t width,
                            uint16_t height, lv_color_format_t format)
{
    return (lv_image_dsc_t){
        .header = {
            .magic = LV_IMAGE_HEADER_MAGIC,
            .cf = format,
            .w = width,
            .h = height,
            .stride = width * 2,
        },
        .data_size = bytes,
        .data = data,
    };
}

static void init_art(void)
{
    ESP_ERROR_CHECK(ponds_end - ponds_start == SCENE_COUNT * POND_BYTES &&
                    fish_end - fish_start == FISH_FRAMES * FISH_BYTES ? ESP_OK : ESP_ERR_INVALID_SIZE);
    for (int index = 0; index < SCENE_COUNT; ++index) {
        ponds[index] = bitmap(ponds_start + index * POND_BYTES, POND_BYTES,
                              POND_WIDTH, POND_WIDTH, LV_COLOR_FORMAT_RGB565);
    }
    for (int index = 0; index < FISH_FRAMES; ++index) {
        fish_frames[index] = bitmap(fish_start + index * FISH_BYTES, FISH_BYTES,
                                    FISH_WIDTH, FISH_HEIGHT, LV_COLOR_FORMAT_RGB565A8);
    }
}

static lv_obj_t *label(lv_obj_t *parent, const lv_font_t *font, uint32_t color, const char *text)
{
    lv_obj_t *object = lv_label_create(parent);
    lv_obj_set_style_text_font(object, font, 0);
    lv_obj_set_style_text_color(object, lv_color_hex(color), 0);
    lv_label_set_text(object, text);
    return object;
}

static void temperature(lv_obj_t *object, int x, int16_t tenths)
{
    if (tenths == SNAPSHOT_NO_TEMPERATURE) {
        lv_label_set_text(object, "-");
    } else {
        int degrees = (tenths + (tenths < 0 ? -5 : 5)) / 10;
        lv_label_set_text_fmt(object, "%d°C", degrees);
    }
    lv_obj_align(object, LV_ALIGN_TOP_MID, x, 107);
}

static void update_readings(void)
{
    bool received = latest.received_at != 0;
    lv_label_set_text(host_label, received && latest.value.host == 2 ? "WINDOWS" : "MAC");
    lv_obj_align(host_label, LV_ALIGN_TOP_MID, 0, 47);
    temperature(cpu_label, -52, received ? latest.value.cpu_tenths : SNAPSHOT_NO_TEMPERATURE);
    temperature(gpu_label, 52, received ? latest.value.gpu_tenths : SNAPSHOT_NO_TEMPERATURE);
}

static void update_scene(int64_t now)
{
    expired = latest.received_at != 0 && now - latest.received_at >= STALE_US;
    const char *status = palettes[SCENE_QUIET].status;
    scene_t next = SCENE_QUIET;
    if (expired) {
        status = "READING EXPIRED";
    } else if (latest.received_at != 0) {
        if (latest.value.heat == HEAT_UNKNOWN) {
            status = "HEAT UNKNOWN";
        } else {
            next = (scene_t)latest.value.heat;
            status = palettes[next].status;
        }
    }
    if (scene != next || lv_image_get_src(pond) == NULL) {
        scene = next;
        lv_image_set_src(pond, &ponds[scene]);
    }
    if (strcmp(lv_label_get_text(status_label), status) != 0) {
        lv_label_set_text(status_label, status);
        lv_obj_align(status_label, LV_ALIGN_BOTTOM_MID, 5, -STATUS_BOTTOM_MARGIN);
        lv_obj_align_to(status_dot, status_label, LV_ALIGN_OUT_LEFT_MID, -8, 0);
        ESP_LOGI("aquarium", "Display status: %s", status);
    }
    lv_color_t color = lv_color_hex(palettes[scene].color);
    lv_obj_set_style_text_color(status_label, color, 0);
    lv_obj_set_style_bg_color(status_dot, color, 0);
    lv_opa_t opacity = expired ? LV_OPA_70 : LV_OPA_COVER;
    lv_obj_set_style_text_opa(cpu_label, opacity, 0);
    lv_obj_set_style_text_opa(gpu_label, opacity, 0);
}

static void swim(lv_timer_t *timer)
{
    int64_t now = esp_timer_get_time();
    if (xQueueReceive(updates, &latest, 0) == pdTRUE) {
        update_readings();
        update_scene(now);
    } else if (!expired && latest.received_at != 0 && now - latest.received_at >= STALE_US) {
        update_scene(now);
    }

    const palette_t *colors = &palettes[scene];
    float seconds = frame_at == 0 ? .05f : fminf((now - frame_at) / 1000000.0f, .1f);
    frame_at = now;
    swim_time += seconds;
    float burst = .5f + .5f * sinf(swim_time * (3 + 3 * colors->stress));
    burst *= burst;
    burst *= burst;
    phase += seconds * colors->speed * (1 + colors->stress * (1.35f * burst - .24f));
    tail_phase += seconds * colors->speed * 11;

    float heading = sinf(phase) < 0 ? -1 : 1;
    direction += (heading - direction) * (.14f + .20f * colors->stress);
    float tail = sinf(tail_phase);
    int pose = tail < -.35f ? 0 : (tail > .35f ? 2 : 1);
    int frame = (direction < 0 ? TAIL_POSES : 0) + pose;
    if (frame != fish_frame) {
        lv_image_set_src(fish, &fish_frames[frame]);
        fish_frame = frame;
    }
    uint32_t width = (uint32_t)(44 + 212 * fabsf(direction));
    lv_image_set_scale_x(fish, width);
    float sway = sinf(phase * 1.25f);
    lv_image_set_rotation(fish, (int32_t)(sway * (38 + 50 * colors->stress)));
    lv_obj_set_pos(fish, SCREEN_WIDTH / 2 - FISH_WIDTH / 2 + (int)(colors->travel * cosf(phase)),
                   245 - FISH_HEIGHT / 2 + (int)(sway * (6 + 7 * colors->stress)));
}

void aquarium_start(void)
{
    init_art();
    updates = xQueueCreate(1, sizeof(timed_snapshot_t));
    ESP_ERROR_CHECK(updates ? ESP_OK : ESP_ERR_NO_MEM);
    lv_display_t *display = bsp_display_start();
    ESP_ERROR_CHECK(display ? ESP_OK : ESP_FAIL);
    ESP_ERROR_CHECK(bsp_display_lock(UINT32_MAX));
    lv_obj_t *root = lv_display_get_screen_active(display);
    lv_obj_remove_flag(root, LV_OBJ_FLAG_SCROLLABLE);

    pond = lv_image_create(root);
    lv_image_set_pivot(pond, 0, 0);
    lv_image_set_scale(pond, 512);
    fish = lv_image_create(root);
    host_label = label(root, &lv_font_montserrat_20, 0xc1d7cc, "");

    lv_obj_t *cpu_title = label(root, &lv_font_montserrat_20, 0xb9d1c5, "CPU");
    lv_obj_align(cpu_title, LV_ALIGN_TOP_MID, -52, 82);
    lv_obj_t *gpu_title = label(root, &lv_font_montserrat_20, 0xb9d1c5, "GPU");
    lv_obj_align(gpu_title, LV_ALIGN_TOP_MID, 52, 82);
    cpu_label = label(root, &lv_font_montserrat_36, 0xedf9f2, "");
    gpu_label = label(root, &lv_font_montserrat_36, 0xedf9f2, "");

    status_dot = lv_obj_create(root);
    lv_obj_remove_style_all(status_dot);
    lv_obj_set_size(status_dot, 7, 7);
    lv_obj_set_style_radius(status_dot, LV_RADIUS_CIRCLE, 0);
    lv_obj_set_style_bg_opa(status_dot, LV_OPA_COVER, 0);
    status_label = label(root, &lv_font_montserrat_20, 0xc5d4d5, "");

    update_readings();
    update_scene(esp_timer_get_time());
    swim(NULL);
    lv_timer_create(swim, FRAME_MS, NULL);
    bsp_display_unlock();
    ESP_ERROR_CHECK(bsp_display_brightness_set(35));
}

#ifdef CONFIG_RHODEUS_USB_AUDIO
static void restart_for_usb(lv_timer_t *timer)
{
    esp_restart();
}

static void change_usb_audio(lv_event_t *event)
{
    lv_obj_t *control = lv_event_get_target_obj(event);
    bool enabled = lv_obj_has_state(control, LV_STATE_CHECKED);
    esp_err_t result = rhodeus_usb_audio_save_mode(enabled);
    if (result != ESP_OK) {
        if (enabled) lv_obj_remove_state(control, LV_STATE_CHECKED);
        else lv_obj_add_state(control, LV_STATE_CHECKED);
        lv_label_set_text(usb_audio_label, "USB ERROR");
        ESP_LOGE("aquarium", "Cannot save USB mode: %s", esp_err_to_name(result));
        return;
    }

    lv_obj_add_state(control, LV_STATE_DISABLED);
    lv_label_set_text(usb_audio_label, "RESTARTING");
    lv_timer_t *restart = lv_timer_create(restart_for_usb, 350, NULL);
    if (restart == NULL) esp_restart();
    else lv_timer_set_repeat_count(restart, 1);
}

void aquarium_add_usb_audio_switch(bool enabled)
{
    ESP_ERROR_CHECK(bsp_display_lock(UINT32_MAX));
    lv_obj_t *root = lv_screen_active();
    usb_audio_label = label(root, &lv_font_montserrat_20, 0xc1d7cc, "USB AUDIO");
    lv_obj_align(usb_audio_label, LV_ALIGN_BOTTOM_MID, -39, -29);
    lv_obj_t *control = lv_switch_create(root);
    lv_obj_set_size(control, 66, 34);
    lv_obj_align(control, LV_ALIGN_BOTTOM_MID, 57, -23);
    lv_obj_set_style_bg_color(control, lv_color_hex(0x277d6e), LV_PART_INDICATOR | LV_STATE_CHECKED);
    if (enabled) lv_obj_add_state(control, LV_STATE_CHECKED);
    lv_obj_add_event_cb(control, change_usb_audio, LV_EVENT_VALUE_CHANGED, NULL);
    bsp_display_unlock();
}
#endif

void aquarium_begin_connection(void)
{
    const timed_snapshot_t empty = {0};
    xQueueOverwrite(updates, &empty);
}

void aquarium_receive(const thermal_snapshot_t *snapshot)
{
    const timed_snapshot_t received = { .value = *snapshot, .received_at = esp_timer_get_time() };
    xQueueOverwrite(updates, &received);
}
