"""Bounded Windows feasibility check for P6 using synthetic 48 kHz stereo PCM.

Run with Python on Windows and ffmpeg/ffprobe on PATH. Each run writes to a
fresh directory under artifacts/p6. The fixtures are intentionally small.
"""

import ctypes
import hashlib
import json
import math
import os
from pathlib import Path
import shutil
import struct
import subprocess
import sys
import tempfile
import time
import wave


RATE = 48_000
CHANNELS = 2
WIDTH = 3
ALIGN = CHANNELS * WIDTH
FRAMES = RATE * 3
CHECKPOINT_FRAMES = 512
RECOVERY_FRAMES = 4_097
ENCODERS = {
    "wav": ("pcm_s24le", ["-c:a", "pcm_s24le"]),
    "flac": ("flac", ["-c:a", "flac", "-sample_fmt", "s32"]),
    "mp3": ("mp3", ["-c:a", "libmp3lame", "-b:a", "192k", "-write_xing", "1"]),
}


class ValidationError(Exception):
    pass


def require(condition, message):
    if not condition:
        raise ValidationError(message)


def execution_log(command, directory):
    with (directory / "commands.txt").open("a", encoding="utf-8") as log:
        log.write(subprocess.list2cmdline([str(arg) for arg in command]) + "\n")


def run(directory, *command):
    execution_log(command, directory)
    result = subprocess.run(command, cwd=directory, capture_output=True, timeout=30)
    if result.returncode:
        raise ValidationError(
            f"{command[0]} exited {result.returncode}: "
            f"{result.stderr.decode('utf-8', errors='replace').strip()}"
        )
    return result.stdout


def fixture_pcm():
    pcm = bytearray()
    for frame in range(FRAMES):
        if frame < RATE // 3:
            frequencies = (997, 1_403)
        elif frame >= FRAMES - RATE // 3:
            frequencies = (1_879, 2_503)
        else:
            frequencies = (439, 613)
        for frequency in frequencies:
            value = round(2_000_000 * math.sin(2 * math.pi * frequency * frame / RATE))
            pcm.extend(value.to_bytes(WIDTH, "little", signed=True))
    return bytes(pcm)


def write_wav(path, pcm):
    with path.open("xb") as handle, wave.open(handle, "wb") as writer:
        writer.setparams((CHANNELS, WIDTH, RATE, 0, "NONE", "not compressed"))
        writer.writeframes(pcm)


def probe(directory, path, *options):
    return json.loads(run(directory, "ffprobe", "-v", "error", *options, "-of", "json", path))


def marker_correlation(expected, actual, start, channel):
    first = start * ALIGN + channel * WIDTH
    last = first + (RATE // 10) * ALIGN
    ref = [int.from_bytes(expected[i:i + WIDTH], "little", signed=True)
           for i in range(first, last, ALIGN)]
    read = [int.from_bytes(actual[i:i + WIDTH], "little", signed=True)
            for i in range(first, last, ALIGN)]
    scale = math.sqrt(sum(x * x for x in ref) * sum(y * y for y in read))
    if scale == 0:
        return 0.0
    return sum(x * y for x, y in zip(ref, read, strict=True)) / scale


def validate(directory, path, target, expected):
    metadata = probe(directory, path, "-show_format", "-show_streams")
    require(metadata["format"]["format_name"] == target, "unexpected container")
    require(len(metadata["streams"]) == 1, "expected one audio stream")
    stream = metadata["streams"][0]
    require(stream["codec_name"] == ENCODERS[target][0], "unexpected codec")
    require(int(stream["sample_rate"]) == RATE, "unexpected sample rate")
    require(stream["channels"] == CHANNELS, "unexpected channel count")
    if target != "mp3":
        require(int(stream["bits_per_raw_sample"]) == WIDTH * 8, "unexpected bit depth")

    decoded = run(
        directory, "ffmpeg", "-nostdin", "-v", "error", "-xerror", "-err_detect", "explode",
        "-i", path, "-map", "0:a:0", "-c:a", "pcm_s24le", "-f", "s24le", "pipe:1",
    )
    frames, remainder = divmod(len(decoded), ALIGN)
    require(remainder == 0, "decoded output contains an incomplete frame")
    expected_frames = len(expected) // ALIGN
    require(frames == expected_frames, f"decoded {frames} frames, expected {expected_frames}")
    reported_duration = float(metadata["format"]["duration"])
    require(abs(reported_duration - expected_frames / RATE) <= 0.1, "implausible duration")

    result = {"decoded_frames": frames, "container_duration_s": reported_duration}
    if target == "mp3":
        # The selected LAME/Xing configuration is expected to decode gaplessly.
        correlations = [marker_correlation(expected, decoded, start, channel)
                        for start in (RATE // 10, FRAMES - RATE // 5)
                        for channel in range(CHANNELS)]
        require(min(correlations) >= 0.95, "missing or shifted MP3 head/tail marker")
        result["minimum_marker_correlation"] = round(min(correlations), 6)
    else:
        require(decoded == expected, "lossless PCM differs from expected data")
        result["pcm_sha256"] = hashlib.sha256(decoded).hexdigest()
    return result


def encode(directory, source, stage, target):
    _, codec_options = ENCODERS[target]
    run(
        directory, "ffmpeg", "-nostdin", "-v", "error", "-xerror", "-n", "-i", source,
        "-map", "0:a:0", *codec_options, "-abort_on", "empty_output_stream", "-f", target, stage,
    )


def publish(directory, source, stage, target_path, target, expected):
    result = validate(directory, stage, target, expected)
    with (directory / stage).open("r+b") as file:
        os.fsync(file.fileno())

    move = ctypes.WinDLL("kernel32", use_last_error=True).MoveFileExW
    move.argtypes = (ctypes.c_wchar_p, ctypes.c_wchar_p, ctypes.c_uint32)
    move.restype = ctypes.c_int
    if not move(str(directory / stage), str(directory / target_path), 0x8):
        raise ctypes.WinError(ctypes.get_last_error())  # MOVEFILE_WRITE_THROUGH only

    reopened = validate(directory, target_path, target, expected)
    require(reopened == result, "validation changed after publication")
    with (directory / "published.json").open("x", encoding="utf-8") as file:
        json.dump({"target": target_path, **reopened}, file, indent=2)
        file.flush()
        os.fsync(file.fileno())
    (directory / source).unlink()
    return reopened


def export_case(root, target, expected, failure=None):
    directory = root / (failure or target)
    directory.mkdir()
    source, stage, destination = "capture.wav", "export.partial", f"result.{target}"
    write_wav(directory / source, expected)
    original = (directory / source).read_bytes()
    encode(directory, source, stage, target)

    if failure == "truncated_mp3":
        complete_duration = probe(directory, stage, "-show_format")["format"]["duration"]
        packets = probe(directory, stage, "-show_packets")["packets"]
        cut = packets[-13]
        stage_path = directory / stage
        complete_bytes = stage_path.stat().st_size
        with stage_path.open("r+b") as file:
            file.truncate(int(cut["pos"]) + int(cut["size"]))
        clipped_duration = probe(directory, stage, "-show_format")["format"]["duration"]
        try:
            publish(directory, source, stage, destination, target, expected)
        except ValidationError as error:
            require("frames, expected" in str(error), f"unexpected rejection: {error}")
            require((directory / source).read_bytes() == original, "recording changed on rejection")
            require(not (directory / destination).exists(), "invalid output was published")
            return {"rejected": str(error), "original_wav_unchanged": True,
                    "complete_duration_s": complete_duration, "clipped_duration_s": clipped_duration,
                    "complete_bytes": complete_bytes, "clipped_bytes": stage_path.stat().st_size}
        raise ValidationError("truncated output was accepted")

    if failure == "destination_collision":
        sentinel = b"Existing user destination fixture"
        (directory / destination).write_bytes(sentinel)
        try:
            publish(directory, source, stage, destination, target, expected)
        except OSError as error:
            require(error.winerror in (80, 183), f"unexpected collision error: {error}")
            require((directory / source).read_bytes() == original, "recording changed on collision")
            require((directory / destination).read_bytes() == sentinel, "existing target changed")
            require((directory / stage).is_file(), "staged export was lost")
            return {"winerror": error.winerror, "original_wav_unchanged": True,
                    "existing_target_unchanged": True, "staged_export_preserved": True}
        raise ValidationError("existing target was overwritten")

    result = publish(directory, source, stage, destination, target, expected)
    require(not (directory / source).exists(), "source persisted after successful publication")
    return {**result, "published_bytes": (directory / destination).stat().st_size,
            "source_removed_after_validation": True}


def crash_writer(source, fixture, ready):
    with wave.open(fixture, "rb") as reader:
        pcm = reader.readframes(RECOVERY_FRAMES)
    with Path(source).open("xb") as handle, wave.open(handle, "wb") as writer:
        writer.setparams((CHANNELS, WIDTH, RATE, 0, "NONE", "not compressed"))
        writer.writeframes(pcm[:CHECKPOINT_FRAMES * ALIGN])
        handle.flush()
        os.fsync(handle.fileno())
        writer.writeframesraw(pcm[CHECKPOINT_FRAMES * ALIGN:])
        handle.write(b"\x12\x34")  # partial interleaved frame, deliberately outside wave writer
        handle.flush()
        os.fsync(handle.fileno())
        with Path(ready).open("xb"):
            pass
        time.sleep(60)  # parent terminates the process before its writer closes


def recover_wav(source, destination):
    # Only the known 44-byte PCM header used by this fixture is supported.
    blob = source.read_bytes()
    fields = struct.unpack("<4sI4s4sIHHIIHH4sI", blob[:44])
    expected_header = (b"WAVE", b"fmt ", 16, 1, CHANNELS, RATE, RATE * ALIGN, ALIGN, WIDTH * 8, b"data")
    require(fields[0] == b"RIFF" and fields[2:12] == expected_header, "unsupported recovery header")
    recovered_frames, discarded_bytes = divmod(len(blob) - 44, ALIGN)
    pcm = blob[44:44 + recovered_frames * ALIGN]
    write_wav(destination, pcm)
    return fields[-1] // ALIGN, recovered_frames, discarded_bytes


def recovery_case(root, expected):
    directory = root / "process_kill"
    directory.mkdir()
    write_wav(directory / "fixture.wav", expected)
    command = [sys.executable, str(Path(__file__).resolve()), "--crash-writer",
               "interrupted.wav", "fixture.wav", "ready"]
    execution_log(command, directory)
    with subprocess.Popen(command, cwd=directory) as child:
        try:
            deadline = time.monotonic() + 15
            while not (directory / "ready").exists():
                require(child.poll() is None, "writer exited before the checkpoint fixture was ready")
                require(time.monotonic() < deadline, "writer did not reach the checkpoint fixture")
                time.sleep(0.05)
        finally:
            if child.poll() is None:
                child.kill()
            exit_code = child.wait(timeout=10)
    require(exit_code != 0, "writer closed normally")
    source = directory / "interrupted.wav"
    original = source.read_bytes()
    declared, recovered, discarded = recover_wav(source, directory / "recovered.wav")
    require((declared, recovered, discarded) == (CHECKPOINT_FRAMES, RECOVERY_FRAMES, 2),
            "unexpected stale-header recovery arithmetic")
    result = validate(directory, "recovered.wav", "wav", expected[:RECOVERY_FRAMES * ALIGN])
    require(source.read_bytes() == original, "interrupted file changed during recovery")
    return {**result, "writer_exit_code": exit_code, "header_frames": declared,
            "discarded_incomplete_frame_bytes": discarded, "interrupted_wav_unchanged": True}


def main():
    require(sys.platform == "win32", "publication and process-kill probe requires Windows")
    for tool in ("ffmpeg", "ffprobe"):
        require(shutil.which(tool), f"{tool} is missing from PATH")
    output_base = Path(__file__).resolve().parents[2] / "artifacts" / "p6"
    output_base.mkdir(parents=True, exist_ok=True)
    root = Path(tempfile.mkdtemp(prefix="run-", dir=output_base))
    print(root, flush=True)
    expected = fixture_pcm()
    results = {"ffmpeg_version": run(root, "ffmpeg", "-version").decode().splitlines()[0]}
    for target in ENCODERS:
        results[target] = export_case(root, target, expected)
    results["truncated_mp3"] = export_case(root, "mp3", expected, "truncated_mp3")
    results["destination_collision"] = export_case(root, "flac", expected, "destination_collision")
    results["process_kill"] = recovery_case(root, expected)
    summary = json.dumps(results, indent=2)
    (root / "result.json").write_text(summary + "\n", encoding="utf-8")
    print(summary)


if __name__ == "__main__":
    if sys.argv[1:2] == ["--crash-writer"]:
        crash_writer(*sys.argv[2:])
    else:
        main()
