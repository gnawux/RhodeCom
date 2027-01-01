#include "ble.h"

#include <string.h>
#include "aquarium.h"
#include "esp_log.h"
#include "host/ble_hs.h"
#include "nimble/nimble_port.h"
#include "nimble/nimble_port_freertos.h"
#include "nvs_flash.h"
#include "services/gap/ble_svc_gap.h"
#include "services/gatt/ble_svc_gatt.h"

static const char *const TAG = "rhodeus_ble";
static const char device_name[] = "Rhodeus Companion";
static uint8_t address_type;

// NimBLE stores UUID bytes in Bluetooth little-endian order.
static const ble_uuid128_t service_id = BLE_UUID128_INIT(
    0x44, 0x8a, 0x3e, 0xb7, 0xe3, 0x65, 0xaa, 0xb0, 0x4c, 0x4f, 0x62, 0x9d, 0xe0, 0x71, 0x8b, 0x6a);
static const ble_uuid128_t snapshot_id = BLE_UUID128_INIT(
    0x44, 0x8a, 0x3e, 0xb7, 0xe3, 0x65, 0xaa, 0xb0, 0x4c, 0x4f, 0x62, 0x9d, 0xe1, 0x71, 0x8b, 0x6a);

static int receive_snapshot(uint16_t connection, uint16_t attribute,
                            struct ble_gatt_access_ctxt *context, void *arg)
{
    if (context->op != BLE_GATT_ACCESS_OP_WRITE_CHR) {
        return BLE_ATT_ERR_WRITE_NOT_PERMITTED;
    }
    uint8_t bytes[SNAPSHOT_SIZE];
    if (OS_MBUF_PKTLEN(context->om) != sizeof(bytes) ||
        os_mbuf_copydata(context->om, 0, sizeof(bytes), bytes) != 0) {
        return BLE_ATT_ERR_INVALID_ATTR_VALUE_LEN;
    }
    thermal_snapshot_t snapshot;
    if (!snapshot_decode(bytes, sizeof(bytes), &snapshot)) {
        return BLE_ATT_ERR_VALUE_NOT_ALLOWED;
    }
    aquarium_receive(&snapshot);
    return 0;
}

static const struct ble_gatt_chr_def characteristics[] = {
    {
        .uuid = &snapshot_id.u,
        .access_cb = receive_snapshot,
        .flags = BLE_GATT_CHR_F_WRITE,
    },
    {0},
};

static const struct ble_gatt_svc_def services[] = {
    {
        .type = BLE_GATT_SVC_TYPE_PRIMARY,
        .uuid = &service_id.u,
        .characteristics = characteristics,
    },
    {0},
};

static int gap_event(struct ble_gap_event *event, void *arg);

static void advertise(void)
{
    const struct ble_hs_adv_fields fields = {
        .flags = BLE_HS_ADV_F_DISC_GEN | BLE_HS_ADV_F_BREDR_UNSUP,
        .uuids128 = &service_id,
        .num_uuids128 = 1,
        .uuids128_is_complete = 1,
    };
    const struct ble_hs_adv_fields scan_response = {
        .name = (const uint8_t *)device_name,
        .name_len = sizeof(device_name) - 1,
        .name_is_complete = 1,
    };
    const struct ble_gap_adv_params parameters = {
        .conn_mode = BLE_GAP_CONN_MODE_UND,
        .disc_mode = BLE_GAP_DISC_MODE_GEN,
    };
    int result = ble_gap_adv_set_fields(&fields);
    if (result == 0) result = ble_gap_adv_rsp_set_fields(&scan_response);
    if (result == 0) {
        result = ble_gap_adv_start(address_type, NULL, BLE_HS_FOREVER, &parameters, gap_event, NULL);
    }
    if (result == 0) ESP_LOGI(TAG, "Advertising as %s", device_name);
    else ESP_LOGE(TAG, "Advertising failed (%d)", result);
}

static int gap_event(struct ble_gap_event *event, void *arg)
{
    switch (event->type) {
        case BLE_GAP_EVENT_CONNECT:
            if (event->connect.status == 0) {
                aquarium_begin_connection();
                ESP_LOGI(TAG, "Host connected");
            } else {
                advertise();
            }
            break;
        case BLE_GAP_EVENT_DISCONNECT:
            ESP_LOGI(TAG, "Host disconnected");
            advertise();
            break;
        case BLE_GAP_EVENT_ADV_COMPLETE:
            advertise();
            break;
    }
    return 0;
}

static void synced(void)
{
    int result = ble_hs_id_infer_auto(0, &address_type);
    if (result != 0) {
        ESP_LOGE(TAG, "No usable Bluetooth address (%d)", result);
        return;
    }
    advertise();
}

static void host_task(void *arg)
{
    nimble_port_run();
    nimble_port_freertos_deinit();
}

void rhodeus_ble_start(void)
{
    ESP_ERROR_CHECK(nvs_flash_init());
    ESP_ERROR_CHECK(nimble_port_init());
    ble_svc_gap_init();
    ble_svc_gatt_init();
    int result = ble_svc_gap_device_name_set(device_name);
    if (result == 0) result = ble_gatts_count_cfg(services);
    if (result == 0) result = ble_gatts_add_svcs(services);
    if (result != 0) {
        ESP_LOGE(TAG, "GATT setup failed (%d)", result);
        return;
    }
    ble_hs_cfg.sync_cb = synced;
    nimble_port_freertos_init(host_task);
}
