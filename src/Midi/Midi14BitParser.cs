using System;
using DjStudio.Core.Common;

namespace DjStudio.Core.Midi
{
    public enum FlxFader
    {
        Channel1 = 0,
        Channel2 = 1,
        Crossfader = 2
    }

    public sealed class FaderMoveEventArgs : EventArgs
    {
        public FlxFader Fader { get; }
        public int Raw14BitValue { get; }
        public double Normalized { get; } // 0.0 to 1.0
        public long QpcTicks { get; }

        public FaderMoveEventArgs(FlxFader fader, int rawValue, double normalized, long qpcTicks)
        {
            Fader = fader;
            Raw14BitValue = rawValue;
            Normalized = normalized;
            QpcTicks = qpcTicks;
        }
    }

    public sealed class ButtonEventArgs : EventArgs
    {
        public int Channel { get; }
        public int NoteNumber { get; }
        public int Velocity { get; }
        public bool IsPressed => Velocity > 0;
        public long QpcTicks { get; }

        public ButtonEventArgs(int channel, int noteNumber, int velocity, long qpcTicks)
        {
            Channel = channel;
            NoteNumber = noteNumber;
            Velocity = velocity;
            QpcTicks = qpcTicks;
        }
    }

    public sealed class Midi14BitParser
    {
        public const int Max14BitValue = 16383;

        private readonly int?[] pendingMsb = new int?[3];
        private readonly int[] lastRawValues = new int[] { -1, -1, -1 };
        private readonly int hysteresisDelta;

        public event EventHandler<FaderMoveEventArgs> FaderMoved;
        public event EventHandler<ButtonEventArgs> ButtonEvent;

        public int Channel1Value => lastRawValues[0] < 0 ? 0 : lastRawValues[0];
        public int Channel2Value => lastRawValues[1] < 0 ? 0 : lastRawValues[1];
        public int CrossfaderValue => lastRawValues[2] < 0 ? Max14BitValue / 2 : lastRawValues[2];

        public double Channel1Normalized => (double)Channel1Value / Max14BitValue;
        public double Channel2Normalized => (double)Channel2Value / Max14BitValue;
        public double CrossfaderNormalized => (double)CrossfaderValue / Max14BitValue;

        public bool HasUserMovedFaders => lastRawValues[0] >= 0 || lastRawValues[1] >= 0 || lastRawValues[2] >= 0;

        public Midi14BitParser() : this(16)
        {
        }

        public Midi14BitParser(int hysteresisThreshold)
        {
            hysteresisDelta = Math.Max(0, hysteresisThreshold);
        }

        public void SetInitialFaderState(int ch1, int ch2, int xfader)
        {
            lastRawValues[0] = Math.Clamp(ch1, 0, Max14BitValue);
            lastRawValues[1] = Math.Clamp(ch2, 0, Max14BitValue);
            lastRawValues[2] = Math.Clamp(xfader, 0, Max14BitValue);
        }

        public void ProcessMessage(uint status, uint data1, uint data2, long qpcTicks = 0)
        {
            if (qpcTicks == 0) qpcTicks = QpcClock.NowTicks;

            uint statusType = status & 0xF0;
            int midiChannel = (int)(status & 0x0F);

            // Note On (0x90) or Note Off (0x80)
            if (statusType == 0x90 || statusType == 0x80)
            {
                int vel = statusType == 0x80 ? 0 : (int)data2;
                ButtonEvent?.Invoke(this, new ButtonEventArgs(midiChannel, (int)data1, vel, qpcTicks));
                return;
            }

            // Continuous Controller
            FlxFader fader;
            int msbController;

            if (status == 0xB0) // Channel 1
            {
                fader = FlxFader.Channel1;
                msbController = 0x13;
            }
            else if (status == 0xB1) // Channel 2
            {
                fader = FlxFader.Channel2;
                msbController = 0x13;
            }
            else if (status == 0xB6) // Crossfader
            {
                fader = FlxFader.Crossfader;
                msbController = 0x1F;
            }
            else
            {
                return;
            }

            int lsbController = msbController + 0x20;
            int faderIdx = (int)fader;

            if (data1 == msbController)
            {
                int msb = (int)(data2 & 0x7F);
                pendingMsb[faderIdx] = msb;

                int currentLsb = (lastRawValues[faderIdx] >= 0) ? (lastRawValues[faderIdx] & 0x7F) : 0;
                int raw14 = (msb << 7) | currentLsb;
                if (msb == 127) raw14 = Max14BitValue;

                int prev = lastRawValues[faderIdx];
                if (prev < 0 || Math.Abs(raw14 - prev) >= hysteresisDelta || raw14 == 0 || raw14 == Max14BitValue)
                {
                    lastRawValues[faderIdx] = raw14;
                    double norm = (double)raw14 / Max14BitValue;
                    FaderMoved?.Invoke(this, new FaderMoveEventArgs(fader, raw14, norm, qpcTicks));
                }
            }
            else if (data1 == lsbController)
            {
                int lsb = (int)(data2 & 0x7F);
                int currentMsb = pendingMsb[faderIdx].HasValue
                    ? pendingMsb[faderIdx].Value
                    : ((lastRawValues[faderIdx] >= 0) ? (lastRawValues[faderIdx] >> 7) : 0);

                int raw14 = (currentMsb << 7) | lsb;
                if (currentMsb == 127 && lsb >= 120) raw14 = Max14BitValue;

                int prev = lastRawValues[faderIdx];
                if (prev < 0 || Math.Abs(raw14 - prev) >= hysteresisDelta || raw14 == 0 || raw14 == Max14BitValue)
                {
                    lastRawValues[faderIdx] = raw14;
                    double norm = (double)raw14 / Max14BitValue;
                    FaderMoved?.Invoke(this, new FaderMoveEventArgs(fader, raw14, norm, qpcTicks));
                }
            }
        }

        public void Reset()
        {
            Array.Clear(pendingMsb, 0, pendingMsb.Length);
            lastRawValues[0] = -1;
            lastRawValues[1] = -1;
            lastRawValues[2] = -1;
        }
    }
}
