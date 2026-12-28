# CrabSense Local UI (kiosk / máy local)

Static UI để test API CrabSense trên máy local.

## Chạy

1. API: `http://localhost:5080` (project `src/CrabSenseBE.Api`)
2. UI:

```powershell
.\start.ps1
```

Mở `http://localhost:5500` và đăng nhập bằng tài khoản được cấp.
Nhập dữ liệu thực tế cho các thao tác ghi. Các script `verify-*` đọc thông tin đăng nhập từ biến môi trường.

```powershell
$env:CRABSENSE_USER='...'; $env:CRABSENSE_PASSWORD='...'
$env:CRABSENSE_EDGE_KEY='...'   # bắt buộc cho POST /api/iot/sensor-data*
```
