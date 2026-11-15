"""Measure the Phase 2 frequency markers in every channel of a capture WAV."""

import argparse
import json
import math
import subprocess
import sys
import tempfile
from array import array
from fractions import Fraction
from pathlib import Path

from signals import MARKERS, SIGNALS


def probe(path):
    output = subprocess.run(
        ["ffprobe", "-v", "error", "-select_streams", "a:0", "-show_streams",
         "-show_format", "-of", "json", "-i", str(path)],
        check=True, capture_output=True, text=True,
    )
    info = json.loads(output.stdout)
    streams = info.get("streams", [])
    if info.get("format", {}).get("format_name") != "wav" or not streams:
        raise ValueError("Eine WAV-Datei mit Audiospur ist erforderlich.")
    stream = streams[0]
    if not stream["codec_name"].startswith("pcm_"):
        raise ValueError("Die Analyse erwartet WAV mit PCM oder IEEE-Float.")
    return stream


def dbfs(amplitude):
    return round(20 * math.log10(amplitude), 2) if amplitude > 0 else None


class MarkerWindow:
    def __init__(self, frames, sample_rate):
        self.weights = [0.5 - 0.5 * math.cos(math.tau * n / frames) for n in range(frames)]
        self.scale = 2 / sum(self.weights)
        self.coefficients = {
            marker: 2 * math.cos(math.tau * hz / sample_rate)
            for marker, hz in MARKERS.items() if hz < sample_rate / 2
        }

    def measure(self, samples):
        weighted = [sample * weight for sample, weight in zip(samples, self.weights)]
        amplitudes = {}
        for marker, coefficient in self.coefficients.items():
            current = previous = 0.0
            for sample in weighted:
                current, previous = sample + coefficient * current - previous, current
            power = current * current + previous * previous - coefficient * current * previous
            amplitudes[marker] = math.sqrt(max(0.0, power)) * self.scale
        return amplitudes


def measure_channels(path, sample_rate, channel_count, threshold, include_windows):
    window_frames = round(sample_rate * 0.25)
    window = MarkerWindow(window_frames, sample_rate)
    stride = 4 * channel_count
    channels = [
        {"index": n + 1, "peak": 0.0, "markers": {marker: {"peak": 0.0,
         "active_windows": 0, "first_frame": None, "last_frame": None} for marker in MARKERS}}
        for n in range(channel_count)
    ]
    total = 0
    windows = []
    command = ["ffmpeg", "-nostdin", "-v", "error", "-xerror", "-i", str(path),
               "-map", "0:a:0", "-c:a", "pcm_f32le", "-f", "f32le", "pipe:1"]
    with tempfile.TemporaryFile() as errors:
        with subprocess.Popen(command, stdout=subprocess.PIPE, stderr=errors) as decoder:
            while data := decoder.stdout.read(stride * window_frames):
                if len(data) % stride:
                    raise ValueError("Unvollständiger decodierter Audio-Frame.")
                frames = len(data) // stride
                values = array("f")
                values.frombytes(data)
                if sys.byteorder != "little":
                    values.byteswap()
                if any(not math.isfinite(value) for value in values):
                    raise ValueError("NaN oder unendlicher Wert im decodierten Audiosignal.")
                analysis = None
                if frames >= sample_rate * 0.05:
                    analysis = window if frames == window_frames else MarkerWindow(frames, sample_rate)
                window_channels = []
                for index, channel in enumerate(channels):
                    samples = values[index::channel_count]
                    channel["peak"] = max(channel["peak"], max(map(abs, samples)))
                    if analysis is None:
                        continue
                    amplitudes = analysis.measure(samples)
                    for name, amplitude in amplitudes.items():
                        marker = channel["markers"][name]
                        marker["peak"] = max(marker["peak"], amplitude)
                        if amplitude >= threshold:
                            marker["active_windows"] += 1
                            if marker["first_frame"] is None:
                                marker["first_frame"] = total
                            marker["last_frame"] = total + frames
                    if include_windows:
                        window_channels.append({name: dbfs(value) for name, value in amplitudes.items()})
                if include_windows and analysis is not None:
                    windows.append({"start_frame": total, "frames": frames, "channels": window_channels})
                total += frames
            if decoder.wait():
                errors.seek(0)
                raise ValueError(errors.read().decode(errors="replace").strip() or "FFmpeg-Decodierfehler.")
    for channel in channels:
        channel["peak_dbfs"] = dbfs(channel.pop("peak"))
        for marker in channel["markers"].values():
            marker["peak_dbfs"] = dbfs(marker.pop("peak"))
    return total, channels, windows


def report(path, args):
    stream = probe(path)
    sample_rate, channel_count = int(stream["sample_rate"]), stream["channels"]
    total, channels, windows = measure_channels(
        path, sample_rate, channel_count, 10 ** (args.threshold_dbfs / 20), args.windows,
    )
    declared = None
    if "duration_ts" in stream and "time_base" in stream:
        declared_frames = int(stream["duration_ts"]) * Fraction(stream["time_base"]) * sample_rate
        if declared_frames.denominator == 1:
            declared = int(declared_frames)
    detected = {
        marker: [channel["index"] for channel in channels
                 if channel["markers"][marker]["active_windows"]]
        for marker in MARKERS
    }
    duration = total / sample_rate
    failures = []
    if not total or (declared is not None and declared != total):
        failures.append(f"Framezahl ungültig oder abweichend: {total} decodiert, {declared} laut ffprobe.")
    if args.channels is not None and channel_count != args.channels:
        failures.append(f"{args.channels} Kanäle erwartet, {channel_count} gefunden.")
    if duration < args.min_duration:
        failures.append(f"Dauer unter {args.min_duration:g} s.")
    for marker, locations in detected.items():
        if marker[0] in args.expect and not locations:
            failures.append(f"Erwarteter Marker {marker} ohne Treffer.")
        if marker[0] in args.forbid and locations:
            failures.append(f"Unerwünschter Marker {marker} in Kanal {locations}.")
    result = {
        "file": str(path), "codec": stream["codec_name"], "sample_rate_hz": sample_rate,
        "reported_bits_per_sample": stream.get("bits_per_sample"),
        "channel_count": channel_count, "channel_layout": stream.get("channel_layout"),
        "frames": total, "ffprobe_frames": declared, "seconds": duration,
        "threshold_dbfs": args.threshold_dbfs, "marker_frequencies_hz": MARKERS,
        "marker_channels": detected, "channels": channels, "failures": failures,
    }
    if args.windows:
        result["windows"] = windows
    return result


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("wav", type=Path)
    parser.add_argument("--expect", action="append", default=[], choices=SIGNALS,
                        help="Beide Marker dieser Quelle irgendwo im Signal verlangen. Wiederholbar.")
    parser.add_argument("--forbid", action="append", default=[], choices=SIGNALS,
                        help="Jeden Marker dieser Quelle in allen Kanälen ausschließen. Wiederholbar.")
    parser.add_argument("--channels", type=int, help="Erwartete Zahl von Audiokanälen.")
    parser.add_argument("--min-duration", type=float, default=0.0, help="Mindestdauer in Sekunden.")
    parser.add_argument("--threshold-dbfs", type=float, default=-45.0,
                        help="Mindestpegel eines Markers, Standard -45 dBFS.")
    parser.add_argument("--windows", action="store_true", help="Pegel pro Analysefenster ausgeben.")
    args = parser.parse_args()
    if set(args.expect) & set(args.forbid):
        parser.error("Eine Quelle kann nicht gleichzeitig erwartet und ausgeschlossen werden.")
    if not -300 <= args.threshold_dbfs <= 0 or not math.isfinite(args.min_duration) or args.min_duration < 0:
        parser.error("Erwartet -300 bis 0 dBFS und eine endliche, nichtnegative Mindestdauer.")
    try:
        result = report(args.wav, args)
    except (OSError, ValueError, subprocess.CalledProcessError) as error:
        message = getattr(error, "stderr", None) or str(error)
        print(message.strip(), file=sys.stderr)
        return 2
    print(json.dumps(result, indent=2, ensure_ascii=True))
    return int(bool(result["failures"]))


if __name__ == "__main__":
    sys.exit(main())
