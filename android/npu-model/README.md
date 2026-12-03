# The quantized YAMNet for Qualcomm NPUs

`android/Halcyon.App/Assets/yamnet-npu.onnx` is Google's YAMNet (Apache 2.0) with its network quantized to 16-bit
activations and 8-bit weights, for the Snapdragons whose NPU doesn't run floating point (the 6 and 7 series). The app
tries the downloaded floating-point model on the NPU first and falls back to this one. Its input is fixed at ten
seconds (160000 samples at 16 kHz) and it gives the class scores only. The audio front end (framing, FFT, mel, log)
and the last layer stay in floating point and run on the processor.

To make it again (Python 3.10 with `onnx onnxruntime soundfile numpy`), in a working folder that has the original
`yamnet.onnx` and `yamnet_class_map.csv` in `../model/`:

    python clips.py <a folder of music> .     # 100 calibration and 50 test stretches of real music
    python prep.py                            # input fixed, shapes folded: static.onnx
    python quant.py 16 yamnet-npu.onnx        # quantizes and compares with the original on the test stretches

With 8-bit activations (`quant.py 8`) it agrees with the original on a song's strongest genre for only 17 clips in 50;
with 16-bit, 49 in 50, and the style scores differ by 0.0006 on average.
