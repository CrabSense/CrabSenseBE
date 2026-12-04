"""Train phân loại cua lột / bình thường bằng YOLO (ultralytics) trên GPU rồi đo trên val và val_hard.

2026-12-03 20:30 (+07): tạo mới. Chạy sau prepare_dataset.py.
  python train_classifier.py --data dataset
Kết quả: runs/crab_cls/weights/best.pt (+ in SHA-256 để đăng ký model).
"""
import argparse
import hashlib
import sys
from pathlib import Path


def sha256(path):
    digest = hashlib.sha256()
    with open(path, "rb") as stream:
        for chunk in iter(lambda: stream.read(1 << 20), b""):
            digest.update(chunk)
    return digest.hexdigest()


def evaluate(model, folder, names):
    """Độ chính xác từng lớp trên một thư mục val."""
    results = {}
    for label in ("molt", "normal"):
        files = sorted((Path(folder) / label).glob("*.jpg"))
        hit = 0
        for file in files:
            probs = model.predict(str(file), verbose=False)[0].probs
            if names[int(probs.top1)] == label:
                hit += 1
        results[label] = (hit, len(files))
    return results


def show(title, results):
    print(title)
    total_hit = total = 0
    for label, (hit, count) in results.items():
        total_hit, total = total_hit + hit, total + count
        print(f"  {label}: {hit}/{count}" + (f" = {hit / count:.0%}" if count else ""))
    if total:
        print(f"  tổng: {total_hit}/{total} = {total_hit / total:.0%}")


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__)
    ap.add_argument("--data", default="dataset")
    ap.add_argument("--model", default="yolo11n-cls.pt", help="trọng số khởi đầu (tự tải)")
    ap.add_argument("--epochs", type=int, default=40)
    ap.add_argument("--imgsz", type=int, default=256)
    ap.add_argument("--batch", type=int, default=16, help="16 vừa với GPU 4 GB (RTX 3050 Laptop)")
    ap.add_argument("--workers", type=int, default=2, help="số luồng đọc ảnh; Windows + RAM ít nên để thấp")
    ap.add_argument("--device", default="0", help="0 = GPU đầu tiên, cpu = không GPU")
    args = ap.parse_args(argv)

    import torch
    from ultralytics import YOLO
    if args.device != "cpu" and not torch.cuda.is_available():
        sys.exit("Không thấy GPU CUDA. Cài PyTorch bản CUDA (xem README) hoặc chạy với --device cpu.")

    model = YOLO(args.model)
    model.train(data=args.data, epochs=args.epochs, imgsz=args.imgsz, batch=args.batch, workers=args.workers, device=args.device,
                project="runs", name="crab_cls", exist_ok=True, patience=12, seed=7,
                # ảnh đã tăng cường sẵn; chỉ giữ lật ngang nhẹ, tắt đổi màu mạnh vì ảnh là hồng ngoại xám.
                hsv_h=0.0, hsv_s=0.0, hsv_v=0.2, fliplr=0.5)
    best = Path("runs") / "crab_cls" / "weights" / "best.pt"
    trained = YOLO(str(best))
    names = trained.names
    show("Val (ảnh gốc, chưa từng thấy):", evaluate(trained, Path(args.data) / "val", names))
    show("Val khó (tối + mờ + nhiễu):", evaluate(trained, Path(args.data) / "val_hard", names))
    print("Model:", best.resolve())
    print("SHA-256:", sha256(best))
    return 0


if __name__ == "__main__":
    sys.exit(main())
