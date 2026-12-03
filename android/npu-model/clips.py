# Ten-second stretches of real music at 16 kHz mono, as the app feeds YAMNet: calibration and held-out test sets.
import os, random, sys, numpy as np, soundfile as sf

root, out = sys.argv[1], sys.argv[2]
files = []
for d, _, names in os.walk(root):
    for n in names:
        if n.lower().endswith(('.flac', '.mp3', '.wav', '.ogg')): files.append(os.path.join(d, n))
random.seed(7)
# spread across albums: at most three songs from one folder
by_dir = {}
for f in files: by_dir.setdefault(os.path.dirname(f), []).append(f)
pick = []
for d, fs in by_dir.items(): pick += random.sample(fs, min(3, len(fs)))
random.shuffle(pick)
clips = []
for f in pick:
    if len(clips) >= 150: break
    try:
        info = sf.info(f)
        if info.duration < 40: continue
        start = int(info.samplerate * info.duration * random.choice([0.25, 0.5, 0.75])) - info.samplerate * 5
        x, rate = sf.read(f, start=start, frames=info.samplerate * 10, dtype='float32', always_2d=True)
        mono = x.mean(axis=1)
        n = int(len(mono) * 16000 / rate)
        pos = np.arange(n) * (rate / 16000)
        mono16 = np.interp(pos, np.arange(len(mono)), mono).astype(np.float32)
        if len(mono16) < 160000: continue
        clips.append(mono16[:160000])
    except Exception as e:
        print('skip', os.path.basename(f)[:40], str(e)[:60])
clips = np.stack(clips)
print(clips.shape, 'from', len(by_dir), 'folders; peak', float(np.abs(clips).max()))
np.save(os.path.join(out, 'calib.npy'), clips[:100])
np.save(os.path.join(out, 'test.npy'), clips[100:])
