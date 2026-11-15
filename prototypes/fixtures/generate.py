"""Generate the three deterministic Phase 2 signal fixtures."""

import math
import sys
import wave
from array import array
from pathlib import Path

from signals import DURATION_SECONDS, SAMPLE_RATE, SIGNALS


def one_second(left_hz, right_hz, pulse_start):
    frames = array("h")
    for frame in range(SAMPLE_RATE):
        time = frame / SAMPLE_RATE
        pulse = max(0.0, min(1.0, (time - pulse_start) / 0.010,
                             (pulse_start + 0.120 - time) / 0.010))
        amplitude = (0.14 + 0.31 * pulse) * 32767
        frames.append(round(amplitude * math.sin(math.tau * left_hz * time)))
        frames.append(round(amplitude * math.sin(math.tau * right_hz * time)))
    if sys.byteorder != "little":
        frames.byteswap()
    return frames.tobytes()


def main():
    project = Path(__file__).resolve().parents[2]
    output = project / "artifacts" / "p1" / "fixtures"
    output.mkdir(parents=True, exist_ok=True)
    for filename, left_hz, right_hz, pulse_start in SIGNALS.values():
        sequence = one_second(left_hz, right_hz, pulse_start)
        path = output / filename
        with wave.open(str(path), "wb") as wav:
            wav.setparams((2, 2, SAMPLE_RATE, SAMPLE_RATE * DURATION_SECONDS, "NONE", ""))
            for _ in range(DURATION_SECONDS):
                wav.writeframesraw(sequence)
        print(path.relative_to(project))


if __name__ == "__main__":
    main()
