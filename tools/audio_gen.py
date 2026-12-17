# -*- coding: utf-8 -*-
"""
程序合成的音效与 BGM（提示词 ⑪）。只用 Python 标准库，结果可复现（固定随机种子）。

用法：python tools/audio_gen.py [输出目录] [名字过滤...]
默认输出到 Client/Assets/Resources/GameRes/（sfx_* → sfx/，bgm_* → bgm/），文件名即资源名（见 CLAUDE.md 命名规则）。
这些是占位级别的正式音频：以后换成 AI 生成或外包的音频时，直接覆盖同名文件即可，代码和配表都不用改。
事件与音效的对应关系在配表 Tables/Datas/sound.xlsx。
"""
import array
import math
import os
import random
import sys
import time
import wave

SR_SFX = 44100
SR_BGM = 32000
TAU = 2 * math.pi


# ================= 基础 =================

def midi(name):
    """'C5' / 'F#4' / 'Bb3' → MIDI 音高"""
    names = {'C': 0, 'D': 2, 'E': 4, 'F': 5, 'G': 7, 'A': 9, 'B': 11}
    n = names[name[0]]
    i = 1
    while i < len(name) and name[i] in '#b':
        n += 1 if name[i] == '#' else -1
        i += 1
    return n + 12 * (int(name[i:]) + 1)


def freq(m):
    return 440.0 * 2 ** ((m - 69) / 12.0)


def zeros(sec, sr):
    return [0.0] * int(sec * sr)


def mix_into(dst, src, at_sec, sr, gain=1.0, wrap=False):
    i0 = int(round(at_sec * sr))
    n = len(dst)
    if wrap:
        for i, v in enumerate(src):
            dst[(i0 + i) % n] += v * gain
    else:
        end = min(len(src), n - i0)
        for i in range(max(0, -i0), end):
            dst[i0 + i] += src[i] * gain


def lowpass(x, cutoff, sr):
    a = 1 - math.exp(-TAU * cutoff / sr)
    y = 0.0
    out = [0.0] * len(x)
    for i, v in enumerate(x):
        y += a * (v - y)
        out[i] = y
    return out


def highpass(x, cutoff, sr):
    lp = lowpass(x, cutoff, sr)
    return [a - b for a, b in zip(x, lp)]


def reverb(x, sr, mix=0.18, size=1.0):
    """Schroeder 混响：4 个梳状 + 2 个全通"""
    combs = [int(d * size * sr / 44100) for d in (1557, 1617, 1491, 1422)]
    fb = 0.78
    out = [0.0] * len(x)
    for d in combs:
        buf = [0.0] * d
        idx = 0
        damp = 0.0
        for i, v in enumerate(x):
            y = buf[idx]
            damp = y * 0.6 + damp * 0.4
            buf[idx] = v + damp * fb
            idx = (idx + 1) % d
            out[i] += y * 0.25
    for d in (int(225 * sr / 44100), int(556 * sr / 44100)):
        buf = [0.0] * d
        idx = 0
        g = 0.5
        res = [0.0] * len(out)
        for i, v in enumerate(out):
            b = buf[idx]
            y = -v + b
            buf[idx] = v + b * g
            idx = (idx + 1) % d
            res[i] = y
        out = res
    return [a * (1 - mix) + b * mix for a, b in zip(x, out)]


def normalize(x, peak=0.89):
    m = max(1e-9, max(abs(v) for v in x))
    k = peak / m
    return [v * k for v in x]


def fade(x, sr, fin=0.0, fout=0.0):
    n_in = int(fin * sr)
    n_out = int(fout * sr)
    for i in range(min(n_in, len(x))):
        x[i] *= i / n_in
    for i in range(min(n_out, len(x))):
        x[len(x) - 1 - i] *= i / n_out
    return x


def trim_silence(x, threshold=0.003):
    """去掉开头的静音（短音效要“一按就响”）"""
    for i, v in enumerate(x):
        if abs(v) > threshold:
            return x[max(0, i - 8):]
    return x


def write_wav(path, x, sr):
    os.makedirs(os.path.dirname(path), exist_ok=True)
    data = array.array('h', (int(max(-1.0, min(1.0, v)) * 32767) for v in x))
    with wave.open(path, 'wb') as w:
        w.setnchannels(1)
        w.setsampwidth(2)
        w.setframerate(sr)
        w.writeframes(data.tobytes())


# ================= 音色 =================

_cache = {}


def cached(fn):
    def wrapper(*args):
        key = (fn.__name__,) + args
        v = _cache.get(key)
        if v is None:
            v = fn(*args)
            _cache[key] = v
        return v
    return wrapper


def additive(f, dur, sr, partials, attack=0.004, release=0.02, vibrato=0.0, vib_delay=0.15):
    """partials：[(频率倍数, 振幅, 衰减系数/秒)]"""
    n = int(dur * sr)
    out = [0.0] * n
    na = max(1, int(attack * sr))
    nr = max(1, int(release * sr))
    for ratio, amp, decay in partials:
        fr = f * ratio
        if fr > sr * 0.45:
            continue
        ph = 0.0
        for i in range(n):
            t = i / sr
            fm = fr
            if vibrato and t > vib_delay:
                fm = fr * (1 + vibrato * math.sin(TAU * 5.5 * t))
            ph += TAU * fm / sr
            out[i] += amp * math.exp(-decay * t) * math.sin(ph)
    for i in range(min(na, n)):
        out[i] *= i / na
    for i in range(min(nr, n)):
        out[n - 1 - i] *= i / nr
    return out


@cached
def marimba(m, dur, sr):
    f = freq(m)
    return additive(f, min(dur + 0.6, 1.4), sr, [(1, 1.0, 5.5), (3.93, 0.35, 16), (9.2, 0.08, 40)], attack=0.002, release=0.05)


@cached
def glock(m, dur, sr):
    f = freq(m)
    return additive(f, 1.6, sr, [(1, 1.0, 2.6), (2.76, 0.4, 6), (5.4, 0.18, 12), (8.9, 0.06, 20)], attack=0.001, release=0.1)


@cached
def musicbox(m, dur, sr):
    f = freq(m)
    return additive(f, 2.2, sr, [(1, 1.0, 1.8), (2.0, 0.25, 4), (4.1, 0.12, 9), (6.3, 0.05, 15)], attack=0.001, release=0.2)


@cached
def bell(m, dur, sr):
    f = freq(m)
    return additive(f, 2.0, sr, [(1, 1.0, 1.6), (2.0, 0.5, 2.5), (2.4, 0.35, 3), (3.0, 0.25, 4), (4.5, 0.15, 6), (5.4, 0.1, 8)], attack=0.001, release=0.2)


@cached
def pluck(m, dur, sr, bright=0.5, seed=0):
    """Karplus-Strong 拨弦（尤克里里 / 拨弦提琴）"""
    f = freq(m)
    period = max(2, int(sr / f))
    rng = random.Random(m * 131 + seed)
    buf = [rng.uniform(-1, 1) for _ in range(period)]
    # 初始噪声先低通，音色更柔
    for _ in range(int(3 * (1 - bright))):
        buf = [(buf[i] + buf[i - 1]) * 0.5 for i in range(period)]
    n = int((dur + 0.3) * sr)
    out = [0.0] * n
    idx = 0
    decay = 0.996
    for i in range(n):
        v = buf[idx]
        nxt = buf[(idx + 1) % period]
        buf[idx] = (v + nxt) * 0.5 * decay
        out[i] = v
        idx = (idx + 1) % period
    # 2ms 起音，避免爆音
    na = int(0.002 * sr)
    for i in range(min(na, n)):
        out[i] *= i / na
    # 按 dur 收尾
    nd = int(dur * sr)
    nr = int(0.08 * sr)
    for i in range(nd, n):
        k = max(0.0, 1 - (i - nd) / nr)
        out[i] *= k
    return out


@cached
def bass(m, dur, sr):
    f = freq(m)
    return additive(f, dur + 0.1, sr, [(1, 1.0, 2.5), (2, 0.35, 4), (3, 0.12, 6)], attack=0.006, release=0.06)


@cached
def brass(m, dur, sr, bright=1.0):
    f = freq(m)
    parts = [(k, (1.0 / k ** 1.1) * (bright if k > 3 else 1), 0.15 + 0.05 * k) for k in range(1, 11)]
    x = additive(f, dur, sr, parts, attack=0.035, release=0.09, vibrato=0.006, vib_delay=0.25)
    return lowpass(x, 3800, sr)


@cached
def pad(m, dur, sr):
    f = freq(m)
    out = [0.0] * int(dur * sr)
    for det in (-0.004, 0.0, 0.004):
        x = additive(f * (1 + det), dur, sr, [(k, 0.5 / k, 0.05) for k in range(1, 7)], attack=0.5, release=0.6)
        for i, v in enumerate(x):
            out[i] += v
    return lowpass(out, 2200, sr)


def noise(sec, sr, seed):
    rng = random.Random(seed)
    return [rng.uniform(-1, 1) for _ in range(int(sec * sr))]


def env_exp(x, sr, decay, attack=0.001):
    na = max(1, int(attack * sr))
    for i in range(len(x)):
        x[i] *= math.exp(-decay * i / sr) * (min(1.0, i / na))
    return x


@cached
def shaker(sr, seed):
    return env_exp(highpass(noise(0.08, sr, seed), 5000, sr), sr, 60, 0.003)


@cached
def brush(sr, seed):
    return env_exp(lowpass(highpass(noise(0.2, sr, seed), 1500, sr), 6000, sr), sr, 18, 0.004)


@cached
def kick(sr):
    n = int(0.25 * sr)
    out = [0.0] * n
    ph = 0.0
    for i in range(n):
        t = i / sr
        f = 50 + 90 * math.exp(-t * 30)
        ph += TAU * f / sr
        out[i] = math.sin(ph) * math.exp(-t * 14)
    return out


def sweep(f0, f1, dur, sr, decay=8.0, shape='exp'):
    n = int(dur * sr)
    out = [0.0] * n
    ph = 0.0
    for i in range(n):
        p = i / n
        f = f0 * (f1 / f0) ** p if shape == 'exp' else f0 + (f1 - f0) * p
        ph += TAU * f / sr
        out[i] = math.sin(ph) * math.exp(-decay * i / sr)
    return out


# ================= 编曲 =================

def parse_bar(s):
    """'E5:1 G5:.5 R:1' → [(拍内起点, 时值, midi 或 None)]"""
    out = []
    t = 0.0
    for tok in s.split():
        name, d = tok.split(':')
        d = float(d)
        out.append((t, d, None if name == 'R' else midi(name)))
        t += d
    return out


CHORDS = {
    'C': ['C', 'E', 'G'], 'Am': ['A', 'C', 'E'], 'F': ['F', 'A', 'C'], 'G': ['G', 'B', 'D'], 'G7': ['G', 'B', 'D', 'F'],
    'Dm': ['D', 'F', 'A'], 'Em': ['E', 'G', 'B'], 'Dm7': ['D', 'F', 'A', 'C'], 'Gm': ['G', 'Bb', 'D'], 'Gm7': ['G', 'Bb', 'D', 'F'],
    'C7': ['C', 'E', 'G', 'Bb'], 'Bb': ['Bb', 'D', 'F'], 'D7': ['D', 'F#', 'A', 'C'], 'A7': ['A', 'C#', 'E', 'G'],
}


def chord_notes(name, low, high):
    """把和弦音排在 [low, high] 的音域内"""
    pcs = [midi(n + '0') % 12 for n in CHORDS[name]]
    lo, hi = midi(low), midi(high)
    return sorted(m for m in range(lo, hi + 1) if m % 12 in pcs)


def root(name, octave):
    n = CHORDS[name][0]
    return midi(n + str(octave))


class Song:
    def __init__(self, bpm, bars, sr, beats_per_bar=4):
        self.bpm = bpm
        self.sr = sr
        self.bars = bars
        self.bpb = beats_per_bar
        self.beat = 60.0 / bpm
        self.length = bars * beats_per_bar * self.beat
        # 渲染两遍再取后一遍：混响和余音自然接回开头，循环无缝
        self.buf = zeros(self.length * 2, sr)

    def at(self, bar, beat):
        return (bar * self.bpb + beat) * self.beat

    def put(self, sample, t, gain):
        for rep in (0, 1):
            mix_into(self.buf, sample, t + rep * self.length, self.sr, gain)

    def loop(self, rev_mix=0.16):
        x = reverb(self.buf, self.sr, rev_mix)
        n = int(self.length * self.sr)
        return x[n:n * 2]


def humanize(seed):
    rng = random.Random(seed)
    return lambda: rng.uniform(-0.006, 0.006)


# ---------------- 大厅：轻快，尤克里里 + 钢片琴，90 BPM ----------------

def bgm_lobby():
    sr = SR_BGM
    prog = ['C', 'Am', 'F', 'G', 'C', 'Am', 'Dm', 'G', 'F', 'G', 'Em', 'Am', 'Dm', 'G7', 'C', 'G']
    melody = [
        "E5:1 G5:1 C6:1 G5:1", "A5:1 G5:.5 E5:.5 C5:2", "F5:1 A5:1 C6:1 A5:1", "G5:1.5 F5:.5 D5:2",
        "E5:.5 F5:.5 G5:1 C6:1 E6:1", "D6:.5 C6:.5 A5:1 E5:2", "F5:1 A5:1 D6:1 C6:1", "B5:1 D6:1 G5:2",
        "A5:1.5 C6:.5 A5:1 F5:1", "G5:1.5 B5:.5 D6:2", "E6:1 D6:.5 B5:.5 G5:2", "C6:1 B5:.5 A5:.5 E5:2",
        "F5:.5 E5:.5 D5:1 A5:1 F5:1", "G5:1 B5:1 D6:1 F6:1", "E6:1.5 D6:.5 C6:2", "R:2 G5:.5 A5:.5 B5:1",
    ]
    s = Song(90, len(prog), sr)
    h = humanize(1)
    strum = [(0, 1.0), (1, 0.7), (1.5, 0.5), (2.5, 0.55), (3, 0.75), (3.5, 0.5)]
    for bar, ch in enumerate(prog):
        voicing = chord_notes(ch, 'G4', 'A5')[:4]
        for beat, vel in strum:
            t0 = s.at(bar, beat)
            down = beat == int(beat)
            order = voicing if down else list(reversed(voicing))
            for k, m in enumerate(order):
                s.put(pluck(m, 0.45, sr, 0.6, k), t0 + k * 0.012 + h(), 0.11 * vel)
        # 贝斯：1、3 拍
        s.put(bass(root(ch, 2), s.beat * 1.6, sr), s.at(bar, 0), 0.32)
        s.put(bass(root(ch, 2) + (7 if bar % 2 else 12), s.beat * 1.4, sr), s.at(bar, 2), 0.24)
        # 旋律（钢片琴）
        for beat, dur, m in parse_bar(melody[bar]):
            if m is not None:
                s.put(glock(m, dur, sr), s.at(bar, beat) + h(), 0.2)
        # 沙锤 + 轻底鼓
        for e in range(8):
            s.put(shaker(sr, e % 3), s.at(bar, e * 0.5), 0.05 if e % 2 == 0 else 0.08)
        s.put(kick(sr), s.at(bar, 0), 0.22)
        s.put(kick(sr), s.at(bar, 2), 0.16)
    return normalize(s.loop(0.14), 0.8), sr


# ---------------- 对局：俏皮，拨弦 + 马林巴 + 轻爵士，110 BPM ----------------

def bgm_game():
    sr = SR_BGM
    A = ['F', 'Dm', 'Gm', 'C7', 'F', 'Dm', 'Gm7', 'C7']
    B = ['Bb', 'Bb', 'F', 'F', 'G7', 'G7', 'C', 'C7']
    C = ['F', 'D7', 'Gm', 'C7', 'Am', 'D7', 'Gm7', 'C7']
    prog = A + B + A + C
    melA = [
        "C5:.5 F5:.5 A5:.5 F5:.5 C6:1 A5:1", "D6:.5 C6:.5 A5:.5 F5:.5 D5:1 R:1", "Bb4:.5 D5:.5 G5:.5 Bb5:.5 A5:1 G5:1",
        "E5:.5 G5:.5 Bb5:1 C6:.5 Bb5:.5 G5:1", "A5:.5 C6:.5 F6:1 E6:.5 D6:.5 C6:1", "A5:1 F5:.5 D5:.5 F5:1 A5:1",
        "G5:.5 A5:.5 Bb5:.5 D6:.5 C6:.5 Bb5:.5 A5:.5 G5:.5", "E5:1 G5:.5 E5:.5 C5:1 R:1",
    ]
    melB = [
        "D5:1 F5:.5 Bb5:.5 D6:1 C6:1", "Bb5:.5 A5:.5 G5:.5 F5:.5 D5:2", "C5:.5 F5:.5 A5:.5 C6:.5 A5:1 F5:1",
        "G5:.5 A5:.5 F5:1 R:2", "B4:.5 D5:.5 G5:.5 B5:.5 D6:1 B5:1", "A5:.5 G5:.5 F5:.5 D5:.5 B4:2",
        "C5:.5 E5:.5 G5:.5 C6:.5 E6:1 C6:1", "Bb5:.5 G5:.5 E5:.5 C5:.5 G5:2",
    ]
    melC = [
        "C6:1 A5:.5 F5:.5 C5:1 F5:1", "F#5:.5 A5:.5 C6:.5 D6:.5 C6:1 A5:1", "Bb5:1 G5:.5 D5:.5 G5:1 Bb5:1",
        "C6:.5 Bb5:.5 G5:.5 E5:.5 C5:2", "E5:.5 A5:.5 C6:.5 E6:.5 C6:1 A5:1", "F#5:.5 A5:.5 D6:1 C6:.5 A5:.5 F#5:1",
        "G5:.5 Bb5:.5 D6:.5 F6:.5 E6:.5 C6:.5 Bb5:.5 G5:.5", "A5:1 G5:.5 E5:.5 F5:1 C5:1",
    ]
    melody = melA + melB + melA + melC
    s = Song(110, len(prog), sr)
    h = humanize(2)
    for bar, ch in enumerate(prog):
        tones = chord_notes(ch, 'F2', 'F3')
        r = root(ch, 2)
        # 行走贝斯（拨弦低音）：根音、三音/五音、经过音
        nxt = prog[(bar + 1) % len(prog)]
        target = root(nxt, 2)
        walk = [r, tones[1] if len(tones) > 1 else r + 4, tones[2] if len(tones) > 2 else r + 7, target + (1 if (bar % 2) else -1)]
        for b, m in enumerate(walk):
            s.put(pluck(m, s.beat * 0.85, sr, 0.3, 7), s.at(bar, b) + h(), 0.34)
        # 拨弦和弦：反拍（2、4 拍）
        voicing = chord_notes(ch, 'A3', 'C5')[:4]
        for b in (1, 3):
            for k, m in enumerate(voicing):
                s.put(pluck(m, s.beat * 0.35, sr, 0.75, k + 3), s.at(bar, b) + k * 0.004 + h(), 0.1)
        # 马林巴旋律
        for beat, dur, m in parse_bar(melody[bar]):
            if m is not None:
                s.put(marimba(m, dur, sr), s.at(bar, beat) + h(), 0.26)
                # 高八度轻轻叠一层，更亮
                s.put(marimba(m + 12, dur, sr), s.at(bar, beat) + h(), 0.05)
        # 刷子鼓：2、4 拍；摇摆感的踩镲
        for b in (1, 3):
            s.put(brush(sr, b), s.at(bar, b), 0.09)
        for e in range(4):
            s.put(shaker(sr, e), s.at(bar, e), 0.05)
            s.put(shaker(sr, e + 4), s.at(bar, e + 0.66), 0.035)
        s.put(kick(sr), s.at(bar, 0), 0.2)
    return normalize(s.loop(0.12), 0.8), sr


# ---------------- 结算：胜利号角（约 7 秒，不循环） ----------------

def bgm_win():
    sr = SR_BGM
    x = zeros(7.5, sr)
    beat = 60 / 132
    lick = [('G4', 0, 0.33), ('C5', 0.33, 0.33), ('E5', 0.66, 0.34), ('G5', 1, 1.0), ('E5', 2, 0.5), ('G5', 2.5, 0.5)]
    for n, b, d in lick:
        mix_into(x, brass(midi(n), d * beat + 0.05, sr), b * beat, sr, 0.28)
        mix_into(x, brass(midi(n) - 12, d * beat + 0.05, sr, 0.6), b * beat, sr, 0.12)
    t = 3 * beat
    for m in ('C5', 'E5', 'G5', 'C6'):
        mix_into(x, brass(midi(m), 3.4, sr), t, sr, 0.17)
    mix_into(x, brass(midi('C3'), 3.4, sr, 0.5), t, sr, 0.22)
    for i, m in enumerate(('C6', 'E6', 'G6', 'C7', 'G6', 'C7')):
        mix_into(x, bell(midi(m), 1, sr), t + i * beat * 0.5, sr, 0.07)
    # 定音鼓滚奏 + 镲片
    for i in range(10):
        mix_into(x, kick(sr), t - 0.6 + i * 0.06, sr, 0.05 + 0.02 * i)
    cym = env_exp(highpass(noise(3.0, sr, 9), 4000, sr), sr, 1.4, 0.01)
    mix_into(x, cym, t, sr, 0.12)
    x = reverb(x, sr, 0.22, 1.2)
    return normalize(fade(x, sr, 0, 0.6), 0.85), sr


# ---------------- 结算：没拿第一（温和、带希望，约 6 秒） ----------------

def bgm_lose():
    sr = SR_BGM
    x = zeros(6.5, sr)
    beat = 60 / 84
    line = [('E6', 0, 1), ('D6', 1, 1), ('C6', 2, 1), ('B5', 3, 1), ('A5', 4, 1.5), ('G5', 5.5, 0.5), ('C6', 6, 2)]
    for n, b, d in line:
        mix_into(x, musicbox(midi(n), d, sr), b * beat, sr, 0.3)
    for ch, b, d in (('F', 0, 4), ('C', 4, 2.5), ('C', 6, 2.6)):
        for m in chord_notes(ch, 'F3', 'E4'):
            mix_into(x, pad(m, d * beat + 0.4, sr), b * beat, sr, 0.06)
    x = reverb(x, sr, 0.25, 1.2)
    return normalize(fade(x, sr, 0, 0.8), 0.75), sr


# ================= 音效 =================

def sfx_dice():
    sr = SR_SFX
    x = zeros(1.3, sr)
    rng = random.Random(11)
    t = 0.0
    gap = 0.07
    amp = 1.0
    while t < 1.0 and amp > 0.08:
        # 一次碰撞：木质共鸣 + 短噪声
        f = rng.uniform(900, 1700)
        hit = additive(f, 0.09, sr, [(1, 1.0, 55), (1.7, 0.5, 70), (2.9, 0.25, 90)], attack=0.0005, release=0.01)
        clack = env_exp(highpass(noise(0.03, sr, rng.randint(0, 999)), 2500, sr), sr, 160)
        mix_into(x, hit, t, sr, 0.5 * amp)
        mix_into(x, clack, t, sr, 0.35 * amp)
        # 第二颗骰子稍错开
        if rng.random() < 0.7:
            mix_into(x, hit, t + rng.uniform(0.01, 0.03), sr, 0.3 * amp)
        t += gap * rng.uniform(0.7, 1.3)
        gap *= 1.12
        amp *= 0.86
    # 桌面低频
    x = [a + b for a, b in zip(x, lowpass(x, 300, sr))]
    return normalize(trim_silence(reverb(x, sr, 0.08, 0.5))), sr


def sfx_hop():
    sr = SR_SFX
    x = sweep(320, 760, 0.12, sr, decay=18)
    thump = sweep(140, 70, 0.08, sr, decay=40)
    y = zeros(0.18, sr)
    mix_into(y, x, 0, sr, 0.6)
    mix_into(y, thump, 0.09, sr, 0.5)
    return normalize(fade(y, sr, 0.003, 0.02), 0.75), sr


def coin_ping(f, sr, seed):
    rng = random.Random(seed)
    parts = [(1, 1.0, 14), (1.47, 0.6, 18), (2.09, 0.45, 22), (2.56, 0.3, 26), (3.8, 0.15, 35)]
    parts = [(r * rng.uniform(0.99, 1.01), a, d) for r, a, d in parts]
    return additive(f, 0.45, sr, parts, attack=0.0005, release=0.05)


def sfx_coins():
    sr = SR_SFX
    x = zeros(1.0, sr)
    rng = random.Random(21)
    t = 0.0
    for i in range(14):
        mix_into(x, coin_ping(rng.uniform(2200, 3400), sr, i), t, sr, rng.uniform(0.35, 0.6) * (1 - i / 22))
        t += rng.uniform(0.025, 0.06)
    clink = env_exp(highpass(noise(0.5, sr, 3), 6000, sr), sr, 9)
    mix_into(x, clink, 0, sr, 0.06)
    return normalize(trim_silence(reverb(x, sr, 0.12, 0.6))), sr


def sfx_cashregister():
    sr = SR_SFX
    x = zeros(1.2, sr)
    # 抽屉“咔哒”
    clk = env_exp(lowpass(highpass(noise(0.05, sr, 5), 1200, sr), 7000, sr), sr, 90)
    mix_into(x, clk, 0, sr, 0.6)
    mix_into(x, clk, 0.05, sr, 0.4)
    # 铃声“叮”
    mix_into(x, bell(midi('E6'), 1, sr), 0.08, sr, 0.5)
    mix_into(x, bell(midi('B6'), 1, sr), 0.08, sr, 0.25)
    for i in range(5):
        mix_into(x, coin_ping(2600 + 180 * i, sr, 40 + i), 0.16 + i * 0.035, sr, 0.18)
    return normalize(trim_silence(reverb(x, sr, 0.12, 0.6))), sr


def sfx_cardflip():
    sr = SR_SFX
    n = noise(0.16, sr, 31)
    # 越来越亮的“唰”
    out = [0.0] * len(n)
    y = 0.0
    for i, v in enumerate(n):
        p = i / len(n)
        a = 1 - math.exp(-TAU * (800 + 5000 * p) / sr)
        y += a * (v - y)
        env = math.sin(math.pi * min(1.0, p * 1.15)) ** 2
        out[i] = y * env
    snap = env_exp(highpass(noise(0.02, sr, 32), 3000, sr), sr, 200)
    x = zeros(0.22, sr)
    mix_into(x, out, 0, sr, 0.9)
    mix_into(x, snap, 0.14, sr, 0.5)
    return normalize(fade(x, sr, 0.002, 0.02), 0.8), sr


def sfx_levelup():
    sr = SR_SFX
    x = zeros(1.6, sr)
    for i, m in enumerate(('C5', 'E5', 'G5', 'C6', 'E6')):
        mix_into(x, glock(midi(m), 0.3, sr), i * 0.07, sr, 0.35)
    mix_into(x, glock(midi('G6'), 0.6, sr), 0.36, sr, 0.3)
    rng = random.Random(41)
    for i in range(10):
        mix_into(x, coin_ping(rng.uniform(4000, 6500), sr, 60 + i), 0.3 + i * 0.05, sr, 0.06)
    return normalize(trim_silence(reverb(x, sr, 0.22, 0.9))), sr


def sfx_fail():
    sr = SR_SFX
    x = zeros(2.0, sr)
    notes = [('Bb3', 0.0, 0.32), ('A3', 0.36, 0.32), ('Ab3', 0.72, 0.32), ('G3', 1.08, 0.85)]
    for i, (n, t, d) in enumerate(notes):
        f = freq(midi(n))
        last = i == len(notes) - 1
        nn = int(d * sr)
        y = [0.0] * nn
        ph = [0.0] * 9
        for k in range(nn):
            tt = k / sr
            bend = 1 - 0.02 * (tt / d)
            vib = 1 + (0.025 * math.sin(TAU * 6 * tt) if last and tt > 0.15 else 0)
            # “哇”的开口：亮度随时间先升后降
            bright = 0.4 + 0.6 * math.sin(math.pi * min(1.0, tt / d))
            v = 0.0
            for h in range(1, 9):
                ph[h] += TAU * f * h * bend * vib / sr
                v += math.sin(ph[h]) / h ** (1.6 - 0.6 * bright)
            y[k] = v
        y = fade(y, sr, 0.03, 0.08)
        mix_into(x, lowpass(y, 2200, sr), t, sr, 0.3)
    return normalize(trim_silence(reverb(x, sr, 0.1, 0.6)), 0.85), sr


def sfx_tap():
    sr = SR_SFX
    x = sweep(1100, 520, 0.06, sr, decay=50)
    return normalize(fade(x, sr, 0.001, 0.01), 0.6), sr


def sfx_turn():
    sr = SR_SFX
    x = zeros(1.4, sr)
    mix_into(x, bell(midi('G5'), 1, sr), 0, sr, 0.45)
    mix_into(x, bell(midi('C6'), 1, sr), 0.16, sr, 0.5)
    mix_into(x, glock(midi('C7'), 0.5, sr), 0.16, sr, 0.08)
    return normalize(trim_silence(reverb(x, sr, 0.18, 0.8)), 0.8), sr


def sfx_tick():
    sr = SR_SFX
    x = additive(1250, 0.06, sr, [(1, 1.0, 80), (2.3, 0.4, 120)], attack=0.0005, release=0.005)
    return normalize(x, 0.6), sr


def sfx_skill():
    sr = SR_SFX
    n = noise(0.55, sr, 51)
    out = [0.0] * len(n)
    y = 0.0
    for i, v in enumerate(n):
        p = i / len(n)
        a = 1 - math.exp(-TAU * (400 + 6000 * math.sin(math.pi * p)) / sr)
        y += a * (v - y)
        out[i] = y * math.sin(math.pi * p) ** 1.5
    x = zeros(1.2, sr)
    mix_into(x, out, 0, sr, 0.5)
    rng = random.Random(52)
    for i in range(8):
        mix_into(x, glock(midi(rng.choice(['C7', 'E7', 'G7', 'A6', 'D7'])), 0.2, sr), 0.25 + i * 0.045, sr, 0.08)
    return normalize(trim_silence(reverb(x, sr, 0.2, 0.8)), 0.8), sr


def sfx_monopoly():
    sr = SR_SFX
    x = zeros(1.8, sr)
    for i, m in enumerate(('C5', 'E5', 'G5')):
        mix_into(x, brass(midi(m), 0.18, sr), i * 0.1, sr, 0.22)
    for m in ('C5', 'E5', 'G5', 'C6'):
        mix_into(x, brass(midi(m), 0.8, sr), 0.3, sr, 0.14)
    for i, m in enumerate(('C6', 'E6', 'G6', 'C7')):
        mix_into(x, glock(midi(m), 0.3, sr), 0.3 + i * 0.06, sr, 0.12)
    cym = env_exp(highpass(noise(1.0, sr, 61), 5000, sr), sr, 4)
    mix_into(x, cym, 0.3, sr, 0.08)
    return normalize(trim_silence(reverb(x, sr, 0.2, 0.9)), 0.85), sr


def sfx_passstart():
    sr = SR_SFX
    x = zeros(1.2, sr)
    rng = random.Random(71)
    for i in range(7):
        mix_into(x, coin_ping(rng.uniform(2400, 3300), sr, 80 + i), i * 0.04, sr, 0.3)
    mix_into(x, bell(midi('A5'), 1, sr), 0.18, sr, 0.35)
    mix_into(x, bell(midi('E6'), 1, sr), 0.28, sr, 0.4)
    return normalize(trim_silence(reverb(x, sr, 0.15, 0.7)), 0.85), sr


def sfx_error():
    sr = SR_SFX
    x = zeros(0.35, sr)
    for i, m in enumerate(('E4', 'C4')):
        f = freq(midi(m))
        y = additive(f, 0.14, sr, [(1, 1.0, 10), (3, 0.25, 14), (5, 0.1, 18)], attack=0.004, release=0.03)
        mix_into(x, lowpass(y, 1500, sr), i * 0.12, sr, 0.5)
    return normalize(trim_silence(x), 0.65), sr


ALL = {
    'sfx_common_dice_01': sfx_dice,
    'sfx_common_hop_01': sfx_hop,
    'sfx_common_coins_01': sfx_coins,
    'sfx_common_cashregister_01': sfx_cashregister,
    'sfx_common_cardflip_01': sfx_cardflip,
    'sfx_common_levelup_01': sfx_levelup,
    'sfx_common_fail_01': sfx_fail,
    'sfx_common_tap_01': sfx_tap,
    'sfx_common_turn_01': sfx_turn,
    'sfx_common_tick_01': sfx_tick,
    'sfx_common_skill_01': sfx_skill,
    'sfx_common_monopoly_01': sfx_monopoly,
    'sfx_common_passstart_01': sfx_passstart,
    'sfx_common_error_01': sfx_error,
    'bgm_common_lobby_01': bgm_lobby,
    'bgm_snowtown_game_01': bgm_game,
    'bgm_common_win_01': bgm_win,
    'bgm_common_lose_01': bgm_lose,
}


def main():
    here = os.path.dirname(os.path.abspath(__file__))
    out_root = sys.argv[1] if len(sys.argv) > 1 else os.path.join(here, '..', 'Client', 'Assets', 'Resources', 'GameRes')
    filters = sys.argv[2:]
    for name, fn in ALL.items():
        if filters and not any(f in name for f in filters):
            continue
        t0 = time.time()
        x, sr = fn()
        if name.startswith('sfx_'):
            # 结尾 30ms 淡出：混响尾巴被截断时不会“咔”一声
            x = fade(list(x), sr, 0, 0.03)
        category = name.split('_')[0]
        path = os.path.join(out_root, category, name + '.wav')
        write_wav(path, x, sr)
        print(f'{name}: {len(x) / sr:.2f}s  {time.time() - t0:.1f}s 生成 → {path}')


if __name__ == '__main__':
    main()
