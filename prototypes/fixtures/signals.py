"""Definitions shared by the Phase 2 signal generator and WAV analyzer."""

SAMPLE_RATE = 48_000
DURATION_SECONDS = 72
SIGNALS = {
    "A": ("A-master.wav", 431, 683, 0.100),
    "B": ("B-cue.wav", 557, 839, 0.350),
    "C": ("C-foreign.wav", 347, 997, 0.600),
}

MARKERS = {
    marker: frequency
    for source, (_, left, right, _) in SIGNALS.items()
    for marker, frequency in ((f"{source}-L", left), (f"{source}-R", right))
}
