"""Chuẩn bị bộ ảnh huấn luyện phân loại cua lột / bình thường.

2026-12-03 20:30 (+07): tạo mới. Chỉ dùng Pillow + numpy (không cần GPU).

Đầu vào : thư mục chứa ảnh tải từ Drive 11_DuLieuHuanLuyen (có thể để lẫn các thư mục Lot, BinhThuong;
          tên file có dạng lot_<yyyymmdd-hhmmss-fff>_<4hex>[_ghichu].jpg hoặc binh_thuong_...).
          Ảnh khong_cua_* được bỏ qua (lớp "không thấy cua" xử lý bằng ngưỡng tin cậy).
Đầu ra  : out/train/{molt,normal}  (ảnh gốc + bản tăng cường: tối hơn, mờ hơn, nhiễu, xoay nhẹ, lật)
          out/val/{molt,normal}    (ảnh gốc, KHÔNG tăng cường)
          out/val_hard/{molt,normal} (ảnh val đã làm tối + mờ + nhiễu, chỉ để thử độ chịu điều kiện xấu)

Chia train/val theo NHÓM (ghi chú = mã hộp/cua, nếu không có thì theo khoảng 10 phút) để ảnh của cùng
một con cua không nằm ở cả hai tập. Tăng cường chỉ làm SAU khi đã chia.
"""
import argparse
import random
import re
import shutil
import sys
from collections import defaultdict
from datetime import datetime
from pathlib import Path

import numpy as np
from PIL import Image, ImageFilter

NAME = re.compile(r"(lot|binh_thuong)_(\d{8})-(\d{6})-(\d{3})(?:-\d+)?_[0-9a-f]{4}(?:_(.+?))?\.jpe?g$", re.I)
CLASS_OF = {"lot": "molt", "binh_thuong": "normal"}
BUCKET_SECONDS = 600


def scan(src):
    items, skipped = [], 0
    for path in sorted(Path(src).rglob("*")):
        if not path.is_file() or path.suffix.lower() not in (".jpg", ".jpeg"):
            continue
        m = NAME.search(path.name)
        if not m:
            skipped += 1
            continue
        when = datetime.strptime(m.group(2) + m.group(3), "%Y%m%d%H%M%S")
        note = (m.group(5) or "").strip("-_").lower()
        items.append({"path": path, "label": CLASS_OF[m.group(1).lower()], "when": when,
                      "group": ("note:" + note) if note else "t:" + str(int(when.timestamp()) // BUCKET_SECONDS)})
    return items, skipped


def split(items, val_ratio, seed):
    """Trả về (train, val, cảnh_báo). Chia theo nhóm cho từng lớp."""
    rng = random.Random(seed)
    train, val, warnings = [], [], []
    for label in ("molt", "normal"):
        rows = [x for x in items if x["label"] == label]
        groups = defaultdict(list)
        for row in rows:
            groups[row["group"]].append(row)
        if len(groups) < 5:
            rows.sort(key=lambda x: x["when"])
            cut = max(1, round(len(rows) * (1 - val_ratio))) if len(rows) > 1 else len(rows)
            train += rows[:cut]
            val += rows[cut:]
            warnings.append(f"Lớp {label}: chỉ có {len(groups)} nhóm, chia theo thời gian (20% ảnh cuối làm val). "
                            "Nên điền ghi chú mã cua/hộp khi chụp để chia chuẩn hơn.")
            continue
        keys = sorted(groups)
        rng.shuffle(keys)
        want = len(rows) * val_ratio
        taken = 0
        for key in keys:
            (val if taken < want else train).extend(groups[key])
            if taken < want:
                taken += len(groups[key])
    return train, val, warnings


def darker_blurrier(img, rng, strong=False):
    """Mô phỏng điều kiện tối hơn, mờ hơn, nhiễu hơn."""
    gain = rng.uniform(0.25, 0.6) if strong else rng.uniform(0.4, 1.15)
    out = np.asarray(img.convert("RGB"), dtype=np.float32) * gain
    out = Image.fromarray(np.clip(out, 0, 255).astype(np.uint8))
    radius = rng.uniform(1.5, 3.0) if strong else rng.choice([0, 0, rng.uniform(0.5, 2.5)])
    if radius > 0:
        out = out.filter(ImageFilter.GaussianBlur(radius))
    sigma = rng.uniform(6, 14) if strong else rng.uniform(0, 10)
    if sigma > 0:
        arr = np.asarray(out, dtype=np.float32) + np.random.default_rng(rng.randrange(1 << 30)).normal(0, sigma, (out.height, out.width, 1))
        out = Image.fromarray(np.clip(arr, 0, 255).astype(np.uint8))
    return out


def augment(img, rng):
    out = darker_blurrier(img, rng)
    if rng.random() < 0.5:
        out = out.transpose(Image.FLIP_LEFT_RIGHT)
    out = out.rotate(rng.uniform(-5, 5), resample=Image.BILINEAR, fillcolor=(0, 0, 0))
    scale = rng.uniform(0.9, 1.0)
    w, h = out.size
    cw, ch = int(w * scale), int(h * scale)
    x, y = rng.randint(0, w - cw), rng.randint(0, h - ch)
    return out.crop((x, y, x + cw, y + ch)).resize((w, h), Image.BILINEAR)


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    ap.add_argument("--src", required=True, help="thư mục ảnh tải từ Drive")
    ap.add_argument("--out", default="dataset", help="thư mục đầu ra")
    ap.add_argument("--val-ratio", type=float, default=0.2)
    ap.add_argument("--aug", type=int, default=5, help="số bản tăng cường cho mỗi ảnh train")
    ap.add_argument("--seed", type=int, default=7)
    args = ap.parse_args(argv)

    items, skipped = scan(args.src)
    if not items:
        sys.exit("Không thấy ảnh lot_* / binh_thuong_* trong " + args.src)
    train, val, warnings = split(items, args.val_ratio, args.seed)
    out = Path(args.out)
    if out.exists():
        shutil.rmtree(out)
    rng = random.Random(args.seed)
    for part in ("train", "val", "val_hard"):
        for label in ("molt", "normal"):
            (out / part / label).mkdir(parents=True)

    for row in train:
        img = Image.open(row["path"]).convert("RGB")
        stem = row["path"].stem
        img.save(out / "train" / row["label"] / (stem + ".jpg"), quality=95)
        for i in range(args.aug):
            augment(img, rng).save(out / "train" / row["label"] / f"{stem}_aug{i}.jpg", quality=92)
    for row in val:
        img = Image.open(row["path"]).convert("RGB")
        img.save(out / "val" / row["label"] / (row["path"].stem + ".jpg"), quality=95)
        darker_blurrier(img, rng, strong=True).save(out / "val_hard" / row["label"] / (row["path"].stem + ".jpg"), quality=92)

    def count(rows, label):
        return sum(1 for x in rows if x["label"] == label)
    print(f"Đọc {len(items)} ảnh hợp lệ, bỏ qua {skipped} file không đúng tên.")
    for label in ("molt", "normal"):
        print(f"  {label}: train {count(train, label)} gốc (+{count(train, label) * args.aug} tăng cường), val {count(val, label)}")
    for text in warnings:
        print("CẢNH BÁO:", text)
    small = [l for l in ("molt", "normal") if count(train, l) < 60]
    if small:
        print("CẢNH BÁO: lớp", ", ".join(small), "có dưới 60 ảnh train gốc, kết quả sẽ không ổn định.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
