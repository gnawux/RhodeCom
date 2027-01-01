#pragma once

#include <stdbool.h>
#include <stddef.h>
#include <stdint.h>

enum { SNAPSHOT_SIZE = 7, SNAPSHOT_NO_TEMPERATURE = INT16_MIN };

typedef enum {
    HEAT_NORMAL = 0,
    HEAT_WARM = 1,
    HEAT_SERIOUS = 2,
    HEAT_CRITICAL = 3,
    HEAT_UNKNOWN = 255,
} heat_level_t;

typedef struct {
    uint8_t host;
    heat_level_t heat;
    int16_t cpu_tenths;
    int16_t gpu_tenths;
} thermal_snapshot_t;

bool snapshot_decode(const uint8_t *data, size_t length, thermal_snapshot_t *snapshot);
