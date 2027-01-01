#include "usb_audio.h"

#include <string.h>
#include "bsp/esp-bsp.h"
#include "esp_check.h"
#include "esp_log.h"
#include "esp_private/usb_phy.h"
#include "nvs.h"
#include "sdkconfig.h"
#include "tusb.h"
#include "usb_device_uac.h"

enum { I2S_CHANNELS = 2, PLAYBACK_CHUNK = 128, UAC_CONTROL_INTERFACE_STRING = 4 };

_Static_assert(CONFIG_UAC_SPEAKER_CHANNEL_NUM == 1 && CONFIG_UAC_MIC_CHANNEL_NUM == I2S_CHANNELS &&
               CONFIG_UAC_BIT_RESOLUTION == 16, "Rhodeus USB audio requires 16-bit PCM, one speaker and two mic channels");

static esp_codec_dev_handle_t speaker;
static esp_codec_dev_handle_t microphone;
static const char *const TAG = "rhodeus_usb";
static const char mode_namespace[] = "rhodeus_usb";
static const char mode_key[] = "audio";

// usb_device_uac 1.3.2 uses string 4 for the audio control interface, which names the device in macOS.
extern const char *string_desc_arr[];

static esp_err_t play(uint8_t *data, size_t length, void *context)
{
    if (length % sizeof(int16_t) != 0) return ESP_ERR_INVALID_SIZE;
    int16_t stereo[PLAYBACK_CHUNK * I2S_CHANNELS];
    while (length > 0) {
        size_t frames = length / sizeof(int16_t);
        if (frames > PLAYBACK_CHUNK) frames = PLAYBACK_CHUNK;
        for (size_t frame = 0; frame < frames; ++frame) {
            int16_t sample;
            memcpy(&sample, data + frame * sizeof(sample), sizeof(sample));
            stereo[frame * I2S_CHANNELS] = sample;
            stereo[frame * I2S_CHANNELS + 1] = sample;
        }
        if (esp_codec_dev_write(speaker, stereo, frames * I2S_CHANNELS * sizeof(int16_t)) != ESP_CODEC_DEV_OK) {
            return ESP_FAIL;
        }
        data += frames * sizeof(int16_t);
        length -= frames * sizeof(int16_t);
    }
    return ESP_OK;
}

static esp_err_t record(uint8_t *data, size_t length, size_t *bytes_read, void *context)
{
    *bytes_read = 0;
    if (esp_codec_dev_read(microphone, data, length) != ESP_CODEC_DEV_OK) return ESP_FAIL;
    *bytes_read = length;
    return ESP_OK;
}

static void set_mute(uint32_t mute, void *context)
{
    esp_codec_dev_set_out_mute(speaker, mute != 0);
}

static void set_volume(uint32_t volume, void *context)
{
    esp_codec_dev_set_out_vol(speaker, volume > 100 ? 100 : volume);
}

static bool audio_enabled(void)
{
    nvs_handle_t storage;
    esp_err_t result = nvs_open(mode_namespace, NVS_READONLY, &storage);
    if (result == ESP_ERR_NVS_NOT_FOUND) return true;
    if (result != ESP_OK) {
        ESP_LOGE(TAG, "Cannot open USB mode setting: %s", esp_err_to_name(result));
        return false;
    }
    uint8_t enabled = 1;
    result = nvs_get_u8(storage, mode_key, &enabled);
    nvs_close(storage);
    if (result != ESP_OK && result != ESP_ERR_NVS_NOT_FOUND) {
        ESP_LOGE(TAG, "Cannot read USB mode setting: %s", esp_err_to_name(result));
        return false;
    }
    return enabled != 0;
}

esp_err_t rhodeus_usb_audio_save_mode(bool enabled)
{
    nvs_handle_t storage;
    esp_err_t result = nvs_open(mode_namespace, NVS_READWRITE, &storage);
    if (result != ESP_OK) return result;
    result = nvs_set_u8(storage, mode_key, enabled);
    if (result == ESP_OK) result = nvs_commit(storage);
    nvs_close(storage);
    if (result == ESP_OK && !enabled) tud_disconnect();
    return result;
}

bool rhodeus_usb_audio_start(void)
{
    if (!audio_enabled()) {
        const usb_phy_config_t serial = {
            .controller = USB_PHY_CTRL_SERIAL_JTAG,
            .target = USB_PHY_TARGET_INT,
        };
        usb_phy_handle_t serial_phy;
        ESP_ERROR_CHECK(usb_new_phy(&serial, &serial_phy));
        return false;
    }
    const i2s_std_config_t i2s = {
        .clk_cfg = I2S_STD_CLK_DEFAULT_CONFIG(CONFIG_UAC_SAMPLE_RATE),
        .slot_cfg = I2S_STD_PHILIPS_SLOT_DEFAULT_CONFIG(I2S_DATA_BIT_WIDTH_16BIT, I2S_SLOT_MODE_STEREO),
        .gpio_cfg = {
            .mclk = BSP_I2S_MCLK,
            .bclk = BSP_I2S_SCLK,
            .ws = BSP_I2S_LCLK,
            .dout = BSP_I2S_DOUT,
            .din = BSP_I2S_DSIN,
        },
    };
    ESP_ERROR_CHECK(bsp_i2c_init());
    ESP_ERROR_CHECK(bsp_audio_init(&i2s));
    speaker = bsp_audio_codec_speaker_init();
    microphone = bsp_audio_codec_microphone_init();
    ESP_ERROR_CHECK(speaker && microphone ? ESP_OK : ESP_FAIL);
    esp_codec_dev_sample_info_t stereo = {
        .sample_rate = CONFIG_UAC_SAMPLE_RATE,
        .channel = I2S_CHANNELS,
        .bits_per_sample = 16,
    };
    ESP_ERROR_CHECK(esp_codec_dev_open(speaker, &stereo));
    ESP_ERROR_CHECK(esp_codec_dev_open(microphone, &stereo));
    ESP_ERROR_CHECK(esp_codec_dev_set_out_vol(speaker, 35));
    ESP_ERROR_CHECK(esp_codec_dev_set_in_gain(microphone, 24));
    uac_device_config_t usb = {
        .output_cb = play,
        .input_cb = record,
        .set_mute_cb = set_mute,
        .set_volume_cb = set_volume,
    };
    string_desc_arr[UAC_CONTROL_INTERFACE_STRING] = CONFIG_UAC_TUSB_PRODUCT;
    ESP_ERROR_CHECK(uac_device_init(&usb));
    return true;
}
