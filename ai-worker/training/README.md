# Train model cua lột / bình thường (GPU RTX 3050 4 GB)

2026-12-03 20:35 (+07): hướng dẫn tạo mới. Hai lớp: `molt` (cua đã lột) và `normal` (bình thường).
"Không thấy cua" xử lý bằng ngưỡng tin cậy sau khi train, không cần train thành lớp.

## 1. Cài một lần (Windows, PowerShell)
```powershell
cd E:\RAS_IOT_BE\CrabSense_Repos\crabsensebe\ai-worker\training
python -m venv .venv
.venv\Scripts\activate
pip install torch torchvision --index-url https://download.pytorch.org/whl/cu121
pip install ultralytics==8.3.228 pillow numpy
python -c "import torch; print(torch.cuda.is_available())"   # phải in True
```

## 2. Lấy ảnh
Tải thư mục Drive `11_DuLieuHuanLuyen` về máy (nút Download trên Drive, giải nén). Có thể để nguyên cả
`Lot`, `BinhThuong`, `KhongCua`; script chỉ dùng ảnh `lot_*` và `binh_thuong_*`.

## 3. Chuẩn bị bộ ảnh (chia train/val trước, tăng cường sau)
```powershell
python prepare_dataset.py --src "D:\anh_huan_luyen" --out dataset
```
Khi chụp, điền **ghi chú** (mã cua hoặc hộp, ví dụ `CUA-03`): script dùng nó để không để ảnh cùng một con ở cả train lẫn val.

## 4. Train
```powershell
python train_classifier.py --data dataset
```
In ra độ chính xác trên `val` (ảnh gốc chưa thấy) và `val_hard` (tối + mờ + nhiễu), cùng đường dẫn `best.pt` và SHA-256.
Hết VRAM thì thêm `--batch 8`. Nên đóng bớt chương trình khác vì RAM thường dùng gần đầy.

## Lưu ý
- ai-worker hiện tải model với `task="detect"`; model phân loại này cần sửa worker (`task="classify"`) trước khi cắm vào hệ thống.
- Điểm trên `val` chỉ đáng tin khi val có nhiều con cua khác nhau; ít con thì điểm dễ cao giả.
