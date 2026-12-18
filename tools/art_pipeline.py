"""
美术流水线（提示词 ⑨ 第 1 步）：Art/source → Art/export

    tools/.venv/Scripts/python tools/art_pipeline.py            # 处理有变化的图
    tools/.venv/Scripts/python tools/art_pipeline.py --all      # 全部重新处理
    tools/.venv/Scripts/python tools/art_pipeline.py --only ui_game_ring_01 --only "icon_*"

依据 docs/ArtSpec.md：
1. 抠图：即梦原图统一是中灰色纯色背景。以四周像素估出背景色，从画面边缘向内“漫水”去掉与背景色相近的连通区域
   （深棕描边会挡住漫水，所以白雪、浅灰烟雾不会被误抠）；被主体包住的灰色空洞（例如圆环中间）交给 rembg 判断是不是背景。
   rembg 的蒙版边缘太软（整块面板会变成半透明），所以只用来判断空洞和做核对，不直接当透明度。
   边缘 2 px 内按与背景色的距离算出半透明度，并去掉混进来的灰色（反预乘）。
2. 去掉远离主体的小碎块（写入报告）。
3. 裁掉透明边，按规格缩放（只缩小不放大），四周留 8 px。不透明的图只缩放。
4. 派生图：地图缩略图、进度条底槽、地主旗的旗面（染色用）。
5. 九宫格：Art/nineslice.json 里没有的条目自动估一个边框写进去（已有的值不动，那是在 Sprite Editor 里调过的）。
6. 问题报告：Art/export/report.md。

依赖装在 tools/.venv（见 tools/README_art.md）。
"""
from __future__ import annotations

import argparse
import fnmatch
import hashlib
import json
import re
import sys
import time
from dataclasses import dataclass, field
from pathlib import Path

import numpy as np
from PIL import Image
from scipy import ndimage

ROOT = Path(__file__).resolve().parent.parent
SOURCE = ROOT / "Art" / "source"
EXPORT = ROOT / "Art" / "export"
ASSET_LIST = ROOT / "Art" / "prompts" / "assets.md"
NINESLICE = ROOT / "Art" / "nineslice.json"
CACHE = EXPORT / ".cache.json"
MANIFEST = EXPORT / "manifest.json"
REPORT = EXPORT / "report.md"

PIPELINE_VERSION = "2"  # 处理逻辑变了就加一，强制全部重做
PAD = 8  # 透明图四周留白（导出后像素）
NAME_RE = re.compile(r"^[a-z]+_[a-z0-9]+_[a-z0-9]+(?:_[a-z0-9]+)*_[0-9]{2,}$")  # 与客户端 AssetNames 一致
IMAGE_EXT = {".png", ".jpg", ".jpeg", ".webp"}

# 抠图阈值（RGB 欧氏距离）
BG_TOL = 26.0  # 与背景色距离小于它的像素可以被漫水吃掉
EDGE_HI = 70.0  # 边缘像素在 BG_TOL..EDGE_HI 之间按比例给半透明
EDGE_BAND = 2  # 只在离背景 2 px 内的边缘做半透明
HOLE_MIN_RATIO = 0.0005  # 被包住的背景色区域至少占画面这么多，才可能是空洞
HOLE_SURE_DIST = 12.0  # 空洞平均色差小于它时直接判为背景（rembg 常把圆环中间当前景）
SHADOW_MIN_LUM = 0.6  # 投影：低饱和、比背景暗、但亮度不低于背景的 60%（更暗的是黑色描边或深色主体）
SHADOW_MAX_CHROMA = 16.0
ISLAND_MIN_RATIO = 0.002  # 小于最大连通块这个比例的碎块会被删掉


@dataclass
class Spec:
    edge: int  # 导出长边
    alpha: bool  # 是否抠图
    nineslice: bool = False
    pivot: str = "center"  # Unity 同步用：center / bottom / diamond（等距格子顶面菱形的中心，按图量出）
    ppu: int = 100
    atlas: str = ""  # 空 = 不入图集
    compress: str = "astc6"  # astc6 / astc8
    max_size: int = 2048


# 顺序匹配，先写特殊的（与 docs/ArtSpec.md §2 一致）
RULES: list[tuple[str, Spec]] = [
    (r"^bg_", Spec(2560, False, compress="astc8", max_size=4096)),
    (r"^tile_", Spec(512, True, pivot="diamond", ppu=256, atlas="board")),
    (r"^building_common_flag(cloth)?_", Spec(128, True, pivot="bottom", ppu=256, atlas="board")),
    (r"^building_", Spec(384, True, pivot="bottom", ppu=256, atlas="board")),
    (r"^char_.+_portrait_", Spec(1152, True)),
    (r"^char_.+_pawn_", Spec(256, True, pivot="bottom", ppu=256, atlas="char")),
    (r"^char_.+_avatar_", Spec(256, True, atlas="char")),
    (r"^card_(chance|fate)_(back|frame)_", Spec(768, True, atlas="card")),
    (r"^card_", Spec(512, False, compress="astc8")),
    (r"^icon_skill_", Spec(192, True, atlas="icon")),
    (r"^icon_", Spec(128, True, atlas="icon")),
    (r"^ui_common_button_", Spec(480, True, nineslice=True, atlas="ui")),
    (r"^ui_(common_(dialog|panel|banner|toast)|game_playercard)_", Spec(1024, True, nineslice=True, atlas="ui")),
    (r"^ui_game_progress(bg)?_", Spec(512, True, atlas="ui")),
    (r"^ui_game_ring_", Spec(512, True, atlas="ui")),
    (r"^ui_game_dice_", Spec(256, True, atlas="ui")),
    (r"^ui_common_badge_", Spec(256, True, atlas="ui")),
    (r"^ui_.+_(title|starting)_", Spec(1024, True)),
    (r"^ui_snowtown_thumb_", Spec(512, False, compress="astc8")),
    (r"^ui_.+_bg_", Spec(1920, False, compress="astc8")),
    (r"^fx_", Spec(128, True, atlas="fx")),
    (r"^logo_", Spec(1024, True)),
]

# 派生图：名字 → (来源, 说明)
DERIVED = {
    "ui_snowtown_thumb_01": ("bg_snowtown_board_01", "地图缩略图，由棋盘底图缩小"),
    "ui_game_progressbg_01": ("ui_game_progress_01", "进度条底槽：把彩色填充换成浅灰，程序在上面叠 Filled 的进度条"),
    "building_common_flagcloth_01": ("building_common_flag_01", "地主旗的旗面（与旗同尺寸），按座位染色后叠在旗上"),
}


def spec_of(name: str) -> Spec | None:
    for pattern, spec in RULES:
        if re.search(pattern, name):
            return spec
    return None


def category_of(name: str) -> str:
    return name.split("_", 1)[0]


def expected_names() -> list[str]:
    """出图清单 assets.md 中的全部文件名（S01 风格参考图除外）"""
    names = []
    for line in ASSET_LIST.read_text(encoding="utf-8").splitlines():
        if not line.startswith("### "):
            continue
        m = re.search(r"\b([a-z]+_[a-z0-9]+_[a-z0-9_]+_\d{2})\b", line)
        if m:
            names.append(m.group(1))
    return names


# ---------------------------------------------------------------- 抠图


@dataclass
class CutResult:
    rgba: np.ndarray
    bg: np.ndarray
    notes: list[str] = field(default_factory=list)
    holes: int = 0
    islands: int = 0
    rembg_iou: float | None = None


def estimate_background(rgb: np.ndarray) -> tuple[np.ndarray, float]:
    """取四周 4 px 宽的边框，用中位数作背景色；返回 (颜色, 边框中与背景相近像素的比例)"""
    b = 4
    border = np.concatenate([
        rgb[:b].reshape(-1, 3), rgb[-b:].reshape(-1, 3),
        rgb[:, :b].reshape(-1, 3), rgb[:, -b:].reshape(-1, 3),
    ]).astype(np.float32)
    color = np.median(border, axis=0)
    close = np.linalg.norm(border - color, axis=1) < BG_TOL
    return color, float(close.mean())


_rembg_session = None


def rembg_mask(img: Image.Image) -> np.ndarray:
    """rembg（u2net）给出的前景概率 0..1；第一次调用时加载模型"""
    global _rembg_session
    from rembg import new_session, remove  # 延迟导入：大部分图用不到

    if _rembg_session is None:
        _rembg_session = new_session("u2net")
    m = remove(img.convert("RGB"), session=_rembg_session, only_mask=True)
    return np.asarray(m, dtype=np.float32) / 255.0


def cut_out(img: Image.Image, use_rembg_check: bool) -> CutResult:
    rgb = np.asarray(img.convert("RGB"), dtype=np.float32)
    h, w, _ = rgb.shape
    bg, border_ratio = estimate_background(rgb)
    notes = []
    if border_ratio < 0.85:
        notes.append(f"背景不是纯色（边框只有 {border_ratio:.0%} 接近背景色），抠图可能不干净")

    dist = np.linalg.norm(rgb - bg, axis=2)
    near = dist < BG_TOL
    # 投影（即梦常在面板右下画一圈软阴影）：低饱和、比背景暗一些
    lum = rgb @ np.array([0.299, 0.587, 0.114], dtype=np.float32)
    bg_lum = float(bg @ np.array([0.299, 0.587, 0.114]))
    chroma = rgb.max(axis=2) - rgb.min(axis=2)
    shadow = (chroma < SHADOW_MAX_CHROMA) & (lum < bg_lum - 2) & (lum > bg_lum * SHADOW_MIN_LUM)

    def edge_connected(region: np.ndarray) -> np.ndarray:
        lab, _ = ndimage.label(region)
        ids = np.unique(np.concatenate([lab[0], lab[-1], lab[:, 0], lab[:, -1]]))
        return np.isin(lab, ids[ids > 0])

    # 从边缘漫水：与边框相连的“近背景色”区域就是背景；再顺着背景吃掉相连的投影
    background = edge_connected(near)
    background |= edge_connected(background | shadow) & (shadow | near)
    labels, _ = ndimage.label(near)

    # 被主体包住的近背景色区域：够大的才去问 rembg
    hole_labels = [l for l in np.unique(labels[near & ~background]) if l > 0]
    sizes = ndimage.sum(np.ones_like(labels), labels, hole_labels) if hole_labels else []
    big_holes = [l for l, s in zip(hole_labels, sizes) if s >= HOLE_MIN_RATIO * h * w]
    mask = None
    holes = 0
    for l in big_holes:
        region = labels == l
        if dist[region].mean() < HOLE_SURE_DIST:
            sure = True
        else:
            # 颜色不太确定时问 rembg
            if mask is None:
                mask = rembg_mask(img)
            sure = mask[region].mean() < 0.5
        if sure:
            background |= region
            holes += 1
    if use_rembg_check and mask is None:
        mask = rembg_mask(img)

    fg = ~background
    # 去掉小碎块
    flabels, n = ndimage.label(fg)
    islands = 0
    if n > 1:
        areas = ndimage.sum(np.ones_like(flabels), flabels, range(1, n + 1))
        keep_min = areas.max() * ISLAND_MIN_RATIO
        small = [i + 1 for i, a in enumerate(areas) if a < keep_min]
        if small:
            fg &= ~np.isin(flabels, small)
            # 只统计肉眼能看见的碎块（噪点不报）
            islands = sum(1 for i, a in enumerate(areas) if a < keep_min and a >= 0.0003 * h * w)

    # 透明度：内部 255；边缘带按与背景色的距离给半透明
    alpha = fg.astype(np.float32)
    band = fg & ndimage.binary_dilation(~fg, iterations=EDGE_BAND)
    soft = np.clip((dist - BG_TOL) / (EDGE_HI - BG_TOL), 0, 1)
    alpha[band] = soft[band]

    # 反预乘：去掉边缘像素里混进来的背景灰
    a = alpha[..., None]
    with np.errstate(divide="ignore", invalid="ignore"):
        color = np.where(a > 0.02, (rgb - (1 - a) * bg) / np.maximum(a, 1e-3), rgb)
    color = np.clip(color, 0, 255)
    rgba = np.dstack([color, alpha * 255]).round().astype(np.uint8)

    iou = None
    if mask is not None:
        m = mask > 0.5
        inter = (m & fg).sum()
        union = (m | fg).sum()
        iou = float(inter / union) if union else 1.0
    return CutResult(rgba, bg, notes, holes, islands, iou)


def residual_background_ratio(rgba: np.ndarray, bg: np.ndarray) -> float:
    """外轮廓 3 px 内、完全不透明却仍接近背景色的像素比例（抠图残留灰边）"""
    opaque = rgba[..., 3] == 255
    outline = opaque & ndimage.binary_dilation(rgba[..., 3] == 0, iterations=3)
    if not outline.any():
        return 0.0
    d = np.linalg.norm(rgba[..., :3].astype(np.float32) - bg, axis=2)
    return float((d[outline] < BG_TOL * 1.5).mean())


# ---------------------------------------------------------------- 缩放与裁边


def resize_premultiplied(img: Image.Image, size: tuple[int, int]) -> Image.Image:
    """先预乘再缩放，避免透明边缘出现黑边/灰边"""
    if img.size == size:
        return img
    return img.convert("RGBa").resize(size, Image.LANCZOS).convert("RGBA")


def fit_long_edge(size: tuple[int, int], target: int) -> tuple[tuple[int, int], bool]:
    """按长边缩放到 target，只缩小不放大；返回 (新尺寸, 是否不够大)"""
    w, h = size
    long = max(w, h)
    if long <= target:
        return (w, h), long < target
    k = target / long
    return (max(1, round(w * k)), max(1, round(h * k))), False


def export_transparent(rgba: np.ndarray, spec: Spec) -> tuple[Image.Image, bool, float]:
    """裁透明边 → 缩放（内容长边 = 规格 - 2×留白）→ 加留白。返回 (图, 尺寸是否不足, 主体占原图长边比例)"""
    ys, xs = np.nonzero(rgba[..., 3])
    if len(xs) == 0:
        raise ValueError("抠图后是空的")
    x0, x1, y0, y1 = xs.min(), xs.max() + 1, ys.min(), ys.max() + 1
    subject_ratio = max(x1 - x0, y1 - y0) / max(rgba.shape[:2])
    img = Image.fromarray(rgba[y0:y1, x0:x1], "RGBA")
    size, small = fit_long_edge(img.size, spec.edge - 2 * PAD)
    img = resize_premultiplied(img, size)
    canvas = Image.new("RGBA", (img.width + 2 * PAD, img.height + 2 * PAD), (0, 0, 0, 0))
    canvas.paste(img, (PAD, PAD))
    return canvas, small, subject_ratio


def export_opaque(img: Image.Image, spec: Spec) -> tuple[Image.Image, bool]:
    size, small = fit_long_edge(img.size, spec.edge)
    rgb = img.convert("RGB")
    return (rgb if rgb.size == size else rgb.resize(size, Image.LANCZOS)), small


# ---------------------------------------------------------------- 派生图


def derive_progress_bg(bar: Image.Image) -> Image.Image:
    """把进度条里饱和的彩色填充换成浅灰（保留明暗），当作底槽"""
    a = np.asarray(bar.convert("RGBA")).astype(np.float32)
    rgb = a[..., :3] / 255.0
    mx, mn = rgb.max(axis=2), rgb.min(axis=2)
    sat = np.where(mx > 0, (mx - mn) / np.maximum(mx, 1e-6), 0)
    lum = rgb @ np.array([0.299, 0.587, 0.114])
    fill = (sat > 0.25) & (a[..., 3] > 0)
    gray = np.clip(0.55 + 0.35 * lum, 0, 1)[..., None] * np.array([0.93, 0.93, 0.97])
    out = a.copy()
    out[..., :3] = np.where(fill[..., None], gray * 255, a[..., :3])
    return Image.fromarray(out.round().astype(np.uint8), "RGBA")


def derive_flag_cloth(flag: Image.Image) -> Image.Image:
    """
    从地主旗里取出旗面：上半部分里低饱和、较亮（白色带阴影）的最大连通块。
    旗杆是棕色、雪堆在下半部分，都不会被选中。输出与旗同尺寸，方便叠放。
    """
    a = np.asarray(flag.convert("RGBA")).astype(np.float32)
    rgb = a[..., :3] / 255.0
    mx, mn = rgb.max(axis=2), rgb.min(axis=2)
    sat = np.where(mx > 0, (mx - mn) / np.maximum(mx, 1e-6), 0)
    h = a.shape[0]
    ys, _ = np.nonzero(a[..., 3] > 0)
    top, bottom = ys.min(), ys.max()
    upper = np.zeros(a.shape[:2], bool)
    upper[top: top + int((bottom - top) * 0.6)] = True
    cand = (a[..., 3] > 0) & (sat < 0.18) & (mx > 0.55) & upper
    labels, n = ndimage.label(cand)
    out = np.zeros_like(a)
    if n:
        areas = ndimage.sum(np.ones_like(labels), labels, range(1, n + 1))
        cloth = labels == (int(np.argmax(areas)) + 1)
        cloth = ndimage.binary_closing(cloth, iterations=2) & (a[..., 3] > 0)
        out[cloth] = a[cloth]
        # 旗面转成灰阶（亮部接近白），乘上座位颜色后明暗还在
        lum = (rgb @ np.array([0.299, 0.587, 0.114]))[cloth]
        out[cloth, 0:3] = (np.clip(lum / max(lum.max(), 1e-6), 0, 1) * 255)[:, None]
    return Image.fromarray(out.round().astype(np.uint8), "RGBA")


def diamond_pivot(img: Image.Image) -> list[float]:
    """
    等距格子：顶面菱形左右两个角所在的那一行就是菱形中心（下面是格子厚度，宽度不再变大）。
    返回 Unity 的归一化轴心 [x, y]（y 从下往上）。
    """
    alpha = np.asarray(img.convert("RGBA"))[..., 3] > 128
    widths = np.array([np.ptp(np.nonzero(r)[0]) + 1 if r.any() else 0 for r in alpha])
    row = int(np.nonzero(widths >= widths.max() * 0.97)[0][0])
    return [0.5, round(1 - (row + 0.5) / alpha.shape[0], 4)]


# ---------------------------------------------------------------- 九宫格


def estimate_nineslice(img: Image.Image) -> list[int]:
    """
    每条边：从外向内扫 3 条线（35%/50%/65% 处），取“最后一道明显的边线”（描边、内框线）再多留 3 px；
    同时不小于圆角半径（由透明度轮廓量出）。高光、渐变这类柔和变化不算边线。
    返回 [左, 下, 右, 上]（Unity Sprite Border 的顺序，含 8 px 留白）。只是初值，最终在 Sprite Editor 里微调。
    """
    a = np.asarray(img.convert("RGBA")).astype(np.float32)
    h, w, _ = a.shape
    ys, xs = np.nonzero(a[..., 3] > 128)
    x0, x1, y0, y1 = xs.min(), xs.max(), ys.min(), ys.max()
    # 预乘后比较，透明区域不会产生假边
    pm = a[..., :3] * (a[..., 3:] / 255.0)

    def last_edge(line: np.ndarray, start: int, limit: int) -> int:
        seg = line[start:start + limit]
        grad = np.linalg.norm(np.diff(seg, axis=0), axis=1)
        strong = np.nonzero(grad > 40)[0]
        return start + (int(strong.max()) + 1 if len(strong) else 0) + 3

    def side(lines: list[np.ndarray], start: int, length: int) -> int:
        return int(np.median([last_edge(l, start, int(length * 0.4)) for l in lines]))

    fr = (0.35, 0.5, 0.65)
    rows = [int(y0 + (y1 - y0) * f) for f in fr]
    cols = [int(x0 + (x1 - x0) * f) for f in fr]
    cw, ch = x1 - x0 + 1, y1 - y0 + 1
    left = side([pm[r] for r in rows], x0, cw)
    right = side([pm[r, ::-1] for r in rows], w - 1 - x1, cw)
    top = side([pm[:, c] for c in cols], y0, ch)
    bottom = side([pm[::-1, c] for c in cols], h - 1 - y1, ch)

    # 圆角：最上面几行从哪里开始不透明
    def first_opaque(line: np.ndarray) -> int:
        nz = np.nonzero(line > 128)[0]
        return int(nz[0]) if len(nz) else 0

    alpha = a[..., 3]
    # 即梦画的边不是绝对平直，所以在离边 12% 处量（量最边上一行会把轻微的弧度当成大圆角）
    ty, lx = int(y0 + ch * 0.12), int(x0 + cw * 0.12)
    by, rx_ = int(y1 - ch * 0.12), int(x1 - cw * 0.12)
    rx = max(first_opaque(alpha[ty]) - x0, first_opaque(alpha[ty, ::-1]) - (w - 1 - x1),
             first_opaque(alpha[by]) - x0, first_opaque(alpha[by, ::-1]) - (w - 1 - x1))
    ry = max(first_opaque(alpha[:, lx]) - y0, first_opaque(alpha[::-1, lx]) - (h - 1 - y1),
             first_opaque(alpha[:, rx_]) - y0, first_opaque(alpha[::-1, rx_]) - (h - 1 - y1))
    left, right = max(left, x0 + rx + 2), max(right, (w - 1 - x1) + rx + 2)
    top, bottom = max(top, y0 + ry + 2), max(bottom, (h - 1 - y1) + ry + 2)
    # 两边加起来要给中间留出空间
    left, right = min(left, w // 2 - 2), min(right, w // 2 - 2)
    top, bottom = min(top, h // 2 - 2), min(bottom, h // 2 - 2)
    return [int(left), int(bottom), int(right), int(top)]


# Art/nineslice.json 的格式（Unity JsonUtility 不支持字典，所以用数组）：
# {"borders": [{"name": "ui_common_button_01", "border": [左, 下, 右, 上]}, ...]}


def load_nineslice() -> dict[str, list[int]]:
    if not NINESLICE.exists():
        return {}
    data = json.loads(NINESLICE.read_text(encoding="utf-8"))
    return {e["name"]: list(e["border"]) for e in data.get("borders", [])}


def save_nineslice(borders: dict[str, list[int]]):
    lines = [f'    {{"name": "{n}", "border": {json.dumps(b)}}}' for n, b in sorted(borders.items())]
    NINESLICE.write_text('{\n  "borders": [\n' + ",\n".join(lines) + "\n  ]\n}\n", encoding="utf-8")


# ---------------------------------------------------------------- 主流程


def file_hash(p: Path) -> str:
    return hashlib.sha1(p.read_bytes()).hexdigest()[:16]


def main() -> int:
    ap = argparse.ArgumentParser(description="Art/source → Art/export")
    ap.add_argument("--all", action="store_true", help="忽略缓存，全部重新处理")
    ap.add_argument("--only", action="append", default=[], help="只处理匹配的文件名（可用通配符，可重复）")
    ap.add_argument("--rembg-check", action="store_true", help="每张透明图都用 rembg 核对一遍（慢）")
    args = ap.parse_args()

    EXPORT.mkdir(parents=True, exist_ok=True)
    cache = json.loads(CACHE.read_text(encoding="utf-8")) if CACHE.exists() and not args.all else {}
    if cache.get("_version") != PIPELINE_VERSION:
        cache = {}
    cache["_version"] = PIPELINE_VERSION
    nineslice = load_nineslice()

    issues: dict[str, list[str]] = {}  # 名字 → 问题

    def issue(name: str, text: str):
        issues.setdefault(name, []).append(text)

    expected = expected_names()
    sources: dict[str, Path] = {}
    for p in sorted(SOURCE.rglob("*")):
        if not p.is_file() or p.suffix.lower() not in IMAGE_EXT:
            continue
        rel = p.relative_to(SOURCE)
        if rel.parts[0] == "即梦":  # 即梦下载目录（候选图），不处理
            continue
        name = p.stem
        if not NAME_RE.match(name):
            issue(name, f"文件名不符合命名规范：`{rel.as_posix()}`")
            continue
        if rel.parts[0] != category_of(name):
            issue(name, f"放错目录：`{rel.as_posix()}`，应在 `{category_of(name)}/`")
        if name in sources:
            issue(name, f"重名：`{rel.as_posix()}`")
            continue
        sources[name] = p

    for name in expected:
        if name not in sources:
            issue(name, "清单中有，但 Art/source 里没有")
    for name in sources:
        if name not in expected:
            issue(name, "不在出图清单 assets.md 里")

    def selected(name: str) -> bool:
        return not args.only or any(fnmatch.fnmatch(name, pat) for pat in args.only)

    stats: dict[str, dict] = cache.setdefault("stats", {})
    processed = 0
    t0 = time.time()
    for name, path in sources.items():
        spec = spec_of(name)
        if spec is None:
            issue(name, "ArtSpec 里没有对应的规格，跳过")
            continue
        out = EXPORT / category_of(name) / f"{name}.png"
        key = f"{file_hash(path)}"
        if not selected(name) or (cache.get(name) == key and out.exists()):
            continue
        processed += 1
        img = Image.open(path)
        st: dict = {"source": list(img.size)}
        if spec.alpha:
            cut = cut_out(img, args.rembg_check)
            for n in cut.notes:
                issue(name, n)
            result, small, ratio = export_transparent(cut.rgba, spec)
            st.update(holes=cut.holes, islands=cut.islands, subject=round(ratio, 3),
                      residual=round(residual_background_ratio(cut.rgba, cut.bg), 3),
                      iou=None if cut.rembg_iou is None else round(cut.rembg_iou, 3))
        else:
            result, small = export_opaque(img, spec)
        st["size"] = list(result.size)
        st["small"] = small
        out.parent.mkdir(parents=True, exist_ok=True)
        result.save(out, optimize=True)
        cache[name] = key
        stats[name] = st
        print(f"  {name:40s} {img.size[0]}x{img.size[1]} → {result.size[0]}x{result.size[1]}", flush=True)

    # 派生图（来源变了才重做）
    for name, (src, _) in DERIVED.items():
        src_out = EXPORT / category_of(src) / f"{src}.png"
        out = EXPORT / category_of(name) / f"{name}.png"
        if not src_out.exists():
            issue(name, f"派生图的来源 {src} 还没有导出")
            continue
        key = "derived:" + str(cache.get(src))
        if not selected(name) and not selected(src):
            continue
        if cache.get(name) == key and out.exists():
            continue
        spec = spec_of(name)
        base = Image.open(src_out)
        if name == "ui_snowtown_thumb_01":
            img, _ = export_opaque(base, spec)
        elif name == "ui_game_progressbg_01":
            img = derive_progress_bg(base)
        else:
            img = derive_flag_cloth(base)
        out.parent.mkdir(parents=True, exist_ok=True)
        img.save(out, optimize=True)
        cache[name] = key
        stats[name] = {"size": list(img.size), "derived": src}
        processed += 1
        print(f"  {name:40s} （派生自 {src}）", flush=True)

    # 九宫格初值
    added = []
    for name in sorted(sources):
        spec = spec_of(name)
        if not spec or not spec.nineslice or name in nineslice:
            continue
        out = EXPORT / category_of(name) / f"{name}.png"
        if out.exists():
            nineslice[name] = estimate_nineslice(Image.open(out))
            added.append(name)
    if added:
        save_nineslice(nineslice)

    # 导出目录里多出来的（源图删了或改名）
    known = set(sources) | set(DERIVED)
    for p in EXPORT.rglob("*.png"):
        if p.stem not in known:
            p.unlink()
            stats.pop(p.stem, None)
            cache.pop(p.stem, None)
            print(f"  删除过期导出 {p.relative_to(EXPORT).as_posix()}")

    # 根据统计生成问题（每次都全量写报告）
    for name, st in stats.items():
        if name not in known:
            continue
        spec = spec_of(name)
        if st.get("small"):
            src = st.get("source", st["size"])
            issue(name, f"原图不够大：导出 {st['size'][0]}×{st['size'][1]}，规格长边 {spec.edge}（原图 {src[0]}×{src[1]}）")
        if st.get("subject") is not None and st["subject"] < 0.35:
            issue(name, f"主体只占原图长边的 {st['subject']:.0%}，四周空白太多")
        if st.get("residual", 0) > 0.05:
            issue(name, f"边缘残留背景灰的比例 {st['residual']:.0%}，检查抠图")
        if st.get("islands"):
            issue(name, f"删掉了 {st['islands']} 个小碎块，确认不是需要的细节")
        if st.get("holes"):
            issue(name, f"中间有 {st['holes']} 个被包住的空洞判为背景，确认正确")
        if st.get("iou") is not None and st["iou"] < 0.9:
            issue(name, f"与 rembg 蒙版的重合度只有 {st['iou']:.0%}，检查抠图")
    cache["stats"] = {k: v for k, v in stats.items() if k in known}

    CACHE.write_text(json.dumps(cache, indent=1, ensure_ascii=False), encoding="utf-8")
    write_manifest(cache["stats"])
    write_report(expected, sources, issues, added, cache["stats"])
    print(f"处理 {processed} 张，用时 {time.time() - t0:.0f}s；问题 {sum(len(v) for v in issues.values())} 条 → {REPORT.relative_to(ROOT).as_posix()}")
    return 0


def write_manifest(stats: dict):
    """给 Unity 同步脚本的导入参数（九宫格边框另在 Art/nineslice.json，方便在 Sprite Editor 调过后回写）"""
    entries = []
    for name in sorted(stats):
        spec = spec_of(name)
        path = EXPORT / category_of(name) / f"{name}.png"
        if spec is None or not path.exists():
            continue
        if spec.pivot == "diamond":
            pivot = diamond_pivot(Image.open(path))
        else:
            pivot = [0.5, 0.0] if spec.pivot == "bottom" else [0.5, 0.5]
        entries.append({
            "name": name,
            "path": f"{category_of(name)}/{name}.png",
            "ppu": spec.ppu,
            "pivot": pivot,
            "atlas": spec.atlas,
            "compress": spec.compress,
            "maxSize": spec.max_size,
            "nineslice": spec.nineslice,
        })
    MANIFEST.write_text(json.dumps({"version": 1, "sprites": entries}, indent=1, ensure_ascii=False) + "\n", encoding="utf-8")


def write_report(expected, sources, issues, nineslice_added, stats):
    lines = ["# 美术流水线问题报告", "",
             f"由 `tools/art_pipeline.py` 生成，不要手改。清单 {len(expected)} 张，源图 {len(sources)} 张，"
             f"导出 {len(stats)} 张（含派生图 {len(DERIVED)} 张）。", ""]
    if nineslice_added:
        lines += ["## 新估算的九宫格边框", "",
                  "写进了 `Art/nineslice.json`，请在 Unity 的 Sprite Editor 里核对后回写。", ""]
        lines += [f"- {n}" for n in nineslice_added] + [""]
    lines += ["## 问题", ""]
    if not issues:
        lines.append("没有问题。")
    for name in sorted(issues):
        for text in issues[name]:
            lines.append(f"- `{name}`：{text}")
    lines += ["", "## 派生图", ""]
    lines += [f"- `{n}` ← `{src}`：{desc}" for n, (src, desc) in DERIVED.items()]
    REPORT.write_text("\n".join(lines) + "\n", encoding="utf-8")


if __name__ == "__main__":
    sys.exit(main())
