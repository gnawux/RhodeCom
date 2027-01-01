#include "aquarium.h"
#include "ble.h"

void app_main(void)
{
    aquarium_start();
    rhodeus_ble_start();
}
