#include "aquarium.h"
#include "ble.h"
#include "sdkconfig.h"

#ifdef CONFIG_RHODEUS_USB_AUDIO
#include "usb_audio.h"
#endif

void app_main(void)
{
    aquarium_start();
    rhodeus_ble_start();
#ifdef CONFIG_RHODEUS_USB_AUDIO
    aquarium_add_usb_audio_switch(rhodeus_usb_audio_start());
#endif
}
