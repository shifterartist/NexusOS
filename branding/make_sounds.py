"""Nexus OS UI sounds, synthesized from scratch in the spirit of the PS5 descriptions
(crisp glassy navigation click, two-note confirm, dark ambient home pad, dreamy boot swell + 4-note motif)."""
import sys, wave, numpy as np

SR = 44100
out = sys.argv[1]

def env(n, attack, decay_tau):
    t = np.arange(n) / SR
    a = np.minimum(1.0, t / max(attack, 1e-4))
    return a * np.exp(-t / decay_tau)

def bell(freq, dur, tau, partials=((1, 1.0), (2.0, 0.25), (2.76, 0.18), (5.4, 0.06))):
    n = int(SR * dur)
    t = np.arange(n) / SR
    s = sum(a * np.sin(2 * np.pi * freq * r * t) * np.exp(-t / (tau / r ** 0.6)) for r, a in partials)
    return s * np.minimum(1.0, t / 0.002)

def reverb(x, wet=0.25, decay=0.35, taps=(0.031, 0.047, 0.061, 0.079, 0.097, 0.113)):
    y = x.copy()
    pad = np.zeros(int(SR * 1.2))
    y = np.concatenate([y, pad])
    for i, d in enumerate(taps):
        k = int(SR * d)
        g = wet * (decay ** (i * 0.5))
        y[k:k + len(x)] += g * x
        # second order echoes
        k2 = int(SR * d * 2.3)
        y[k2:k2 + len(x)] += g * 0.5 * x
    return y

def norm(x, peak_db):
    x = x / (np.max(np.abs(x)) + 1e-9)
    return x * 10 ** (peak_db / 20)

def fade_tail(x, ms=20):
    n = int(SR * ms / 1000)
    x[-n:] *= np.linspace(1, 0, n)
    return x

def save(name, x, stereo_width=0.0):
    x = np.clip(x, -1, 1)
    if stereo_width > 0:
        d = int(SR * 0.011)
        r = np.concatenate([np.zeros(d), x[:-d]])
        l = x * (1 - stereo_width * 0.3) + r * stereo_width * 0.3
        rr = x * (1 - stereo_width * 0.3) + np.roll(x, d // 2) * stereo_width * 0.3
        data = np.stack([l, rr], axis=1)
        ch = 2
    else:
        data = x[:, None]
        ch = 1
    with wave.open(f'{out}/{name}', 'wb') as w:
        w.setnchannels(ch); w.setsampwidth(2); w.setframerate(SR)
        w.writeframes((data * 32767).astype('<i2').tobytes())

# --- navigation: very short crisp glassy tick ---
n = int(SR * 0.09)
t = np.arange(n) / SR
tick = (np.sin(2 * np.pi * 2650 * t) * 0.8 + np.sin(2 * np.pi * 5300 * t) * 0.25 + np.sin(2 * np.pi * 1325 * t) * 0.2) * env(n, 0.0008, 0.018)
noise = np.random.default_rng(1).standard_normal(n) * env(n, 0.0002, 0.0025) * 0.15
nav = fade_tail(tick + noise, 10)
save('navigation.wav', norm(reverb(nav, wet=0.12)[:int(SR * 0.25)], -9))

# --- activation: two quick bell notes going up a fifth ---
a = bell(1318.5, 0.5, 0.16)
b = bell(1975.5, 0.7, 0.22)
x = np.zeros(int(SR * 0.9))
x[:len(a)] += a * 0.8
o = int(SR * 0.075)
x[o:o + len(b)] += b
act = fade_tail(reverb(x, wet=0.3)[:int(SR * 1.1)], 80)
save('activation.wav', norm(act, -7), stereo_width=0.6)

# --- background: dark slow ambient pad, seamless 96 s loop ---
dur = 96.0
n = int(SR * dur)
t = np.arange(n) / SR
rng = np.random.default_rng(7)
# chord cycle (A minor colour, no major resolution): Am(add9) -> Fmaj7 -> Dm9 -> Em7, 24 s each
chords = [
    [110.0, 164.81, 220.0, 246.94, 329.63],
    [87.31, 130.81, 174.61, 220.0, 329.63],
    [73.42, 146.83, 174.61, 220.0, 329.63],
    [82.41, 123.47, 164.81, 196.0, 293.66],
]
seg = n // len(chords)
pad = np.zeros(n)
for ci, chord in enumerate(chords):
    for f in chord:
        for det in (-0.12, 0.0, 0.13):
            ph = rng.uniform(0, 2 * np.pi)
            voice = np.sin(2 * np.pi * (f + det) * t + ph) + 0.3 * np.sin(2 * np.pi * 2 * (f + det) * t + ph)
            # smooth crossfading window centred on this chord's segment (wraps around for the loop)
            centre = (ci + 0.5) * seg
            dist = np.minimum(np.abs(np.arange(n) - centre), n - np.abs(np.arange(n) - centre))
            w = np.clip(1.0 - (dist - seg * 0.35) / (seg * 0.5), 0, 1)
            w = 0.5 - 0.5 * np.cos(np.pi * w)
            pad += voice * w / (f ** 0.35)
# slow movement + airy noise
lfo = 0.75 + 0.25 * np.sin(2 * np.pi * t / dur * 6)
air = np.convolve(rng.standard_normal(n), np.ones(400) / 400, mode='same') * 0.6
pad = pad * lfo + air
# gentle low-pass by moving average
pad = np.convolve(pad, np.ones(9) / 9, mode='same')
save('background.wav', norm(pad, -14), stereo_width=1.0)

# --- boot: dreamy swell, then a 4-note motif and a soft final tone ---
dur = 6.0
n = int(SR * dur)
t = np.arange(n) / SR
swell = np.zeros(n)
for f in (146.83, 220.0, 293.66, 440.0, 659.25):
    for det in (-0.2, 0.0, 0.21):
        swell += np.sin(2 * np.pi * (f + det) * t + rng.uniform(0, 6.28)) / (f ** 0.3)
swell *= np.clip(t / 2.2, 0, 1) ** 1.6 * np.clip((dur - t) / 1.5, 0, 1)
motif = np.zeros(n)
for i, f in enumerate((1174.66, 1760.0, 1479.98, 2349.32)):
    s = bell(f, 2.2, 0.55)
    o = int(SR * (2.0 + i * 0.32))
    end = min(n, o + len(s))
    motif[o:end] += s[:end - o] * (0.9 if i < 3 else 1.1)
boot = swell * 0.55 + motif * 0.45
boot = reverb(boot, wet=0.35, decay=0.5)[:n]
save('boot.wav', norm(fade_tail(boot, 300), -6), stereo_width=1.0)
print('ok')
