idf_component_register(
    SRCS "main.c" "ble.c" "snapshot.c" "aquarium.c"
    INCLUDE_DIRS "."
    PRIV_REQUIRES bt esp_timer nvs_flash
    EMBED_FILES "assets/ponds.rgb565" "assets/fish.rgb565a8"
)
