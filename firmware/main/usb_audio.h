#pragma once

#include <stdbool.h>
#include "esp_err.h"

bool rhodeus_usb_audio_start(void);
esp_err_t rhodeus_usb_audio_save_mode(bool enabled);
