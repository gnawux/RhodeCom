set(sources "main.c" "ble.c" "snapshot.c" "aquarium.c")
if(CONFIG_RHODEUS_USB_AUDIO)
    list(APPEND sources "usb_audio.c")
endif()

idf_component_register(
    SRCS ${sources}
    INCLUDE_DIRS "."
    PRIV_REQUIRES bt esp_timer nvs_flash usb espressif__tinyusb
    EMBED_FILES "assets/ponds.rgb565" "assets/fish.rgb565a8"
)
