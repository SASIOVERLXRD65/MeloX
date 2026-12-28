"""Generate original test signals only. No external audio or network input.
Run with Python 3 and FFmpeg. Only the compressed fixtures are committed.
"""
from pathlib import Path
import math
import struct
import subprocess
import tempfile
import wave

folder = Path(__file__).resolve().parent
with tempfile.TemporaryDirectory() as directory:
    for extension, rate, channels, codec in [
        ("mp3", 44100, 2, "libmp3lame"),
        ("m4a", 48000, 2, "aac"),
        ("flac", 48000, 1, "flac"),
    ]:
        source = Path(directory) / "tone.wav"
        with wave.open(str(source), "wb") as wav:
            wav.setparams((channels, 2, rate, 0, "NONE", ""))
            data = bytearray()
            for i in range(2*rate):
                hz = 330 if i < rate else 770
                value = round(1000*math.sin(math.tau*hz*i/rate))
                data.extend(struct.pack("<h", value))
                if channels == 2:
                    data.extend(struct.pack("<h", -value//2))
            wav.writeframes(data)
        subprocess.run(["ffmpeg","-v","error","-y","-i",str(source),"-map_metadata","-1",
                        "-c:a",codec,str(folder/("tone."+extension))],check=True)
