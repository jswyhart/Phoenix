# The 8-bit YAMNet: the network (its convolutions) quantized, the audio front end and the last layer left in floating
# point (they run on the processor). Then how far its answers are from the original's, on music it wasn't calibrated on.
import sys, numpy as np, onnx, onnxruntime as ort
from onnxruntime.quantization import quantize_static, CalibrationDataReader, QuantFormat, QuantType, CalibrationMethod

act = QuantType.QUInt16 if len(sys.argv) > 1 and sys.argv[1] == '16' else QuantType.QUInt8
out = sys.argv[2] if len(sys.argv) > 2 else 'q8.onnx'
m = onnx.load('static.onnx')
body = [n.name for n in m.graph.node if n.op_type in ('Conv', 'Relu', 'GlobalAveragePool')]
print(len(body), 'nodes to quantize')

class Reader(CalibrationDataReader):
    def __init__(self): self.it = iter(np.load('calib.npy'))
    def get_next(self):
        x = next(self.it, None)
        return None if x is None else {'waveform': x}

quantize_static('static.onnx', out, Reader(), quant_format=QuantFormat.QDQ, per_channel=True,
                activation_type=act, weight_type=QuantType.QInt8, nodes_to_quantize=body,
                calibrate_method=CalibrationMethod.MinMax,
                extra_options={'WeightSymmetric': True, 'ActivationSymmetric': False, 'DedicatedQDQPair': False})

# ---- compare with the original, the way the app reads it ----
import csv
styles = {
    'electronic': ["Electronic music", "House music", "Techno", "Dubstep", "Drum and bass", "Electronica", "Electronic dance music", "Trance music", "Disco"],
    'hiphop': ["Hip hop music", "Rapping", "Reggae", "Funk", "Grime music"],
    'rock': ["Rock music", "Heavy metal", "Punk rock", "Grunge", "Progressive rock", "Rock and roll", "Psychedelic rock"],
    'pop': ["Pop music"],
    'acoustic': ["Folk music", "Country", "Acoustic guitar", "Bluegrass", "Middle Eastern music", "Music of Latin America"],
    'jazz': ["Jazz", "Blues", "Soul music", "Rhythm and blues", "Swing music"],
    'classical': ["Classical music", "Opera", "Orchestra", "Choir", "Ambient music", "New-age music"],
    'vocal': ["Singing", "Vocal music", "A capella", "Male singing", "Female singing"],
    'speech': ["Speech", "Narration, monologue", "Conversation"],
}
rows = list(csv.reader(open('../model/yamnet_class_map.csv', encoding='utf-8')))[1:]
index = {r[2].lower(): int(r[0]) for r in rows}
groups = {s: [index[c.lower()] for c in cs if c.lower() in index] for s, cs in styles.items()}
def style_scores(scores): return {s: float(scores[:, ix].max(axis=1).mean()) for s, ix in groups.items()}

a = ort.InferenceSession('static.onnx', providers=['CPUExecutionProvider'])
b = ort.InferenceSession(out, providers=['CPUExecutionProvider'])
test = np.load('test.npy')
worst_class, worst_style, mean_style, same_top = 0, 0, [], 0
for x in test:
    fa, fb = a.run(None, {'waveform': x})[0], b.run(None, {'waveform': x})[0]
    worst_class = max(worst_class, float(np.abs(fa - fb).max()))
    sa, sb = style_scores(fa), style_scores(fb)
    d = [abs(sa[k] - sb[k]) for k in sa]
    worst_style = max(worst_style, max(d)); mean_style.append(np.mean(d))
    genres = [k for k in sa if k not in ('vocal', 'speech')]
    same_top += max(genres, key=lambda k: sa[k]) == max(genres, key=lambda k: sb[k])
import os
print(f'{out}: {os.path.getsize(out)/1e6:.1f} MB; on {len(test)} unseen clips: worst class score difference {worst_class:.3f}, '
      f'worst style difference {worst_style:.3f}, mean style difference {np.mean(mean_style):.4f}, same strongest genre {same_top}/{len(test)}')
