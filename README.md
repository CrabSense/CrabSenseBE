# CrabSenseBE

> Backend API + PostgreSQL cho **CrabSense / CrabGuardian** — phần mềm vận hành trại nuôi cua lột.

Repo này triển khai **Member 1 (BE/DB)** theo workbook `CrabGuardian_Spec_Workbook.xlsx` (sheet `03_Module`, `06_API`, `04_Bang_DB`).

## Vai trò trong hệ thống

| Mục | Nội dung (Excel) |
|-----|------------------|
| Module | MOD-AUTH, MOD-FARM, MOD-HARVEST, MOD-FROZEN, MOD-TRACE, MOD-MARKET, MOD-SALES, MOD-SYS (+ API cho IoT/AI) |
| FR chính | FR-1, FR-3, FR-6, FR-7, FR-8, FR-10, FR-A |
| Platform | ASP.NET Core API + PostgreSQL (Swagger) |
| DB | 28 nhóm bảng — script `01` → `05` (`CrabSense_Full.sql`) |

## 11 module sản phẩm (sheet 03_Module)

1. **Authentication & User** — JWT, RBAC: `admin` / `operator` / `viewer` / `system_admin` / `sales`
2. **Farm Management** — Area / Row / Box / Crab / Lot / Batch + **Operation Log**
3. **IoT Monitoring** — API ingest sensor + Device management (firmware/battery/RSSI)
4. **AI Decision Support** — nhận detection, inspection, feedback, recommendation, dataset
5. **Harvest Management** — `harvest_voucher` / `harvest_line` + softshell window
6. **Frozen Inventory** — `frozen_lot` + expiry alert
7. **QR Traceability** — `qr_code` + `traceability_link` (public lookup)
8. **Marketplace** — Quotation → Order → Packing → Shipping → Completed + `delivery`
9. **Customer & Sales** — customer types, price M/L, payment, invoice (`payment_status`, không cần cổng TT online)
10. **Reports & Analytics** — harvest / inventory / sales / mortality / WQ / AI accuracy
11. **System Administration** — farm_settings, Notification Center, alert thresholds

## Database (sheet 04_Bang_DB — 28 nhóm)

| STT | Bảng | Nhóm |
|-----|------|------|
| 1 | app_user | Auth (+ role sales) |
| 2 | water_system / zone / flow | RAS |
| 3–5 | sensor*, device, water_measurement | IoT |
| 6–10 | crop_batch, farming_*, box/crab/lot, operation_log, feed/molting… | Nuôi |
| 11–12 | alert_threshold / alert / notification* | Cảnh báo + Notify Center |
| 13–18 | video_*, ai_* | Video + AI Decision |
| 19–21 | harvest_*, frozen_*, qr/trace | TH + Đông + QR |
| 22–28 | customer, price_*, sales_order*, delivery, payment/invoice, inventory_txn/pre_order, farm_settings | Sales / Marketplace / System |

Nguồn schema: `Cap_Ras/database/CrabSense_Full.sql` (gộp script 01+02+03+05 + seed).

## API (sheet 06_API)

Contract chuẩn JSON:

```json
{ "success": true, "message": null, "data": { } }
```

Nhóm endpoint chính (xem full trong Excel `06_API` ~176 API):

- `/api/auth/*`, `/api/users/*`
- `/api/farming-areas`, `/api/farming-rows`, `/api/boxes`, `/api/crabs`, `/api/crab-lots`
- `/api/iot/sensor-data`, `/api/sensors`, `/api/devices`, `/api/water-systems`
- `/api/alerts`, `/api/alert-thresholds`, `/api/notifications`, `/api/notification-channels`
- `/api/videos`, `/api/ai/detections|feedback|recommendations|datasets`, `/api/inspections`
- `/api/harvest-vouchers`, `/api/frozen-lots`, `/api/qr-codes`, `/api/traceability/{code}`
- `/api/customers`, `/api/price-lists`, `/api/sales-orders`, `/api/deliveries`, `/api/payments`, `/api/invoices`
- `/api/operation-logs`, `/api/reports/*`, `/api/dashboard/overview`, `/api/settings`

## Edge sync (từ CrabSenseKiosk)

Kiosk tại trại **không** chỉ gọi CRUD nghiệp vụ — còn:

- `POST /api/sync/hdf5` — nhận file HDF5 đã seal + metadata (`farm_id`, `device_code`, chunk time, checksum)
- Index object storage (MinIO/S3) + bảng `hdf5_uploads`
- Hot path tùy chọn: `POST /api/iot/sensor-data` khi Kiosk online

Luồng: **IoT + AI WQ → Kiosk (HDF5) → BE**.

Kiosk đã đăng ký gửi JSON mẫu nén gzip tới `POST /api/kiosk-archives/edge/files/{id}/samples` bằng khóa Kiosk riêng, kèm SHA-256 file HDF5 đã đóng tại máy. BE tạo lại file từ mẫu, đối chiếu SHA-256, lưu MinIO và ghi thông tin file trước khi xác nhận. Endpoint tải file dạng multipart vẫn hỗ trợ Kiosk cũ. Quản lý đặt chính sách ở **Quản lý Kiosk → Lưu trữ HDF5** và xem bảng, biểu đồ theo nguồn hoặc tải file ở **Quản lý lưu trữ → File HDF5 của Kiosk**.

Sao lưu lên Drive chỉ khởi động khi đặt `Hdf5Archive__EnableDriveBackup=true` trên BE, dùng provider Google Drive và cấu hình thư mục Drive riêng tư cho media. Web chỉ báo đã sao lưu sau khi BE đọc lại bản Drive và xác minh SHA-256. Bản sao đã xác minh có thể tải riêng trên Web.
dotnet run --project src/CrabSenseBE.Api
dotnet run --project src/CrabSenseBE.Api --no-launch-profile --urls http://0.0.0.0:5080
## Stack đề xuất

- ASP.NET Core 8 (N-Layer: Api / Application / Domain / Infrastructure)
- PostgreSQL 14+
- JWT + RBAC (+ API key thiết bị cho sync edge)
- MinIO / S3 cho archive HDF5
- Docker Compose (API + Postgres + MinIO)

## Liên kết repo anh em

| Repo | Vai trò |
|------|---------|
| [CrabSenseFE](https://github.com/CrabSense/CrabSenseFE) | Web admin/operator/sales |
| [CrabSenseApp](https://github.com/CrabSense/CrabSenseApp) | Mobile hiện trường |
| [CrabSenseKiosk](https://github.com/CrabSense/CrabSenseKiosk) | Edge tại trại: IoT+AI WQ → HDF5 → BE (**không** sales/payment) |
| [CrabSenseIot](https://github.com/CrabSense/CrabSenseIot) | ESP32 / gateway firmware |
| [CrabSenseAIWaterQualityAnalysis](https://github.com/CrabSense/CrabSenseAIWaterQualityAnalysis) | AI Decision + phân tích WQ |

## Nguồn Excel

`CrabGuardian_Spec_Workbook.xlsx` — sheets: `01_Chuc_nang_FR`, `03_Module`, `04_Bang_DB`, `06_API`, `08_Vai_tro`.
# Dừng process cũ nếu đang chiếm port/DLL
Stop-Process -Name "CrabSenseBE.Api" -Force -ErrorAction SilentlyContinue

# Chạy lại (LAN + port 5080)
dotnet run --project src/CrabSenseBE.Api --no-launch-profile --urls http://0.0.0.0:5080
