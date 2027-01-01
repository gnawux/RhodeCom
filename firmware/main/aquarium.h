#pragma once

#include "snapshot.h"

void aquarium_start(void);
void aquarium_begin_connection(void);
void aquarium_receive(const thermal_snapshot_t *snapshot);
