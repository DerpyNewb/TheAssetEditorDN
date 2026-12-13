#nullable enable
using Shared.GameFormats.Wwise.Wem.V132;
using System.IO;
using NAudio.CoreAudioApi;
using NAudio.Vorbis;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using Shared.GameFormats.Audio.Containers.Ogg;

namespace Editors.Audio.SoundTriggers
{
    /// <summary>Plays sound sources by id, any number at once. Each source is decoded once to 48 kHz stereo and kept; every Play starts a new
    /// voice over that copy, so the same sound triggered twice sounds twice. It plays on its own output device, apart from the Audio Explorer's SoundEngine.</summary>
    public sealed class SoundTriggerMixer : IDisposable
    {
        public static readonly WaveFormat Format = WaveFormat.CreateIeeeFloatWaveFormat(48000, 2);
        static readonly ILogger s_logger = Logging.Create<SoundTriggerMixer>();

        // Guards the cache, the disposed flag and every change to the mixer's inputs. Decoding and the device's own calls stay outside it.
        readonly object _gate = new();
        readonly Dictionary<uint, float[]> _cache = [];
        readonly MixingSampleProvider _mixer = new(Format) { ReadFully = true };
        IWavePlayer? _device;
        bool _disposed;

        /// <param name="openDevice">False builds the mixer with no output device, for tests that read <see cref="Output"/> themselves.</param>
        /// <param name="latencyMs">The device's buffer length. A shorter one starts a sound sooner and is likelier to crackle.</param>
        public SoundTriggerMixer(bool openDevice = true, int latencyMs = 30)
            // WASAPI first. WaveOut is the fallback, at 60 ms or more, a floor that was chosen and not measured.
            : this(openDevice
                ? [() => new WasapiOut(AudioClientShareMode.Shared, true, latencyMs), () => new WaveOutEvent { DesiredLatency = Math.Max(latencyMs, 60), NumberOfBuffers = 3 }]
                : [])
        {
        }

        /// <summary>Plays through the first device whose Init and Play do not throw. One that throws is disposed; when every one throws,
        /// the last one's failure is thrown. NAudio's devices throw from Init when they cannot open, and never from Play, which only
        /// starts their thread: a device that cannot start reports it later, through <see cref="DeviceStopped"/>.</summary>
        internal SoundTriggerMixer(IReadOnlyList<Func<IWavePlayer>> devices)
        {
            for (var i = 0; i < devices.Count; i++)
            {
                IWavePlayer? device = null;
                try
                {
                    device = devices[i]();
                    device.Init(_mixer);
                    // Before Play: the device's thread reads the handlers when it fails, so a failure that comes first would be lost.
                    device.PlaybackStopped += (_, e) =>
                    {
                        if (e.Exception != null)
                            DeviceStopped?.Invoke(e.Exception);
                    };
                    device.Play();
                    _device = device;
                    return;
                }
                catch when (i < devices.Count - 1)
                {
                    device?.Dispose();
                }
                catch
                {
                    device?.Dispose();
                    throw;
                }
            }
        }

        /// <summary>The device stopped by itself, with this failure, as WasapiOut and WaveOutEvent report a device that cannot start.
        /// Raised on the thread NAudio raises PlaybackStopped on: the device's own, or the context the device was made on.</summary>
        public event Action<Exception>? DeviceStopped;

        /// <summary>What the device plays. Always fills a read, with silence when no voice is sounding.</summary>
        public ISampleProvider Output => _mixer;

        /// <summary>Decodes the source and keeps it. False when the bytes are null or do not decode, or the mixer is disposed, which asks
        /// for no bytes. A source that is already prepared is not asked for again. In SuperView, Prepare and Keep run only on its background
        /// chain, one job at a time, so two calls never decode the same source at once.</summary>
        public bool Prepare(uint sourceId, Func<byte[]?> wemBytes)
        {
            lock (_gate)
            {
                if (_disposed)
                    return false;
                if (_cache.ContainsKey(sourceId))
                    return true;
            }

            var pcm = Decode(wemBytes());
            if (pcm == null)
                return false;

            lock (_gate)
            {
                if (_disposed)
                    return false;
                _cache[sourceId] = pcm;
            }
            return true;
        }

        /// <summary>Starts a new voice. A source that is not prepared is ignored, which after Dispose is every source.</summary>
        public void Play(uint sourceId)
        {
            lock (_gate)
            {
                if (!_cache.TryGetValue(sourceId, out var pcm))
                    return;

                try
                {
                    _mixer.AddMixerInput(new Voice(pcm));
                }
                catch (InvalidOperationException)
                {
                    // NAudio takes 1,024 voices at most. A device that is not reading never ends one, so the extra one is dropped.
                }
            }
        }

        public void StopAll()
        {
            lock (_gate)
                _mixer.RemoveAllMixerInputs();
        }

        /// <summary>Drops every cached source that is not in the set. A voice already playing finishes on its own.</summary>
        public void Keep(IEnumerable<uint> sourceIds)
        {
            var keep = sourceIds.ToHashSet();
            lock (_gate)
            {
                foreach (var id in _cache.Keys.Where(id => !keep.Contains(id)).ToList())
                    _cache.Remove(id);
            }
        }

        public void Dispose()
        {
            IWavePlayer? device;
            lock (_gate)
            {
                _disposed = true;
                _mixer.RemoveAllMixerInputs();
                _cache.Clear();
                device = _device;
                _device = null;
            }

            // Outside the lock, so Play and Prepare do not wait while WasapiOut joins its thread. The device thread reads Output under the
            // mixer's own lock, never this one. Dispose never throws, as Close runs it: a Stop that throws (WaveOutEvent's, when
            // waveOutReset fails) still lets the device go, and what either throws is logged.
            if (device == null)
                return;
            foreach (var step in new Action[] { device.Stop, device.Dispose })
            {
                try
                {
                    step();
                }
                catch (Exception e)
                {
                    s_logger.Here().Warning($"SuperView sound: the output device failed to close: {e.Message}");
                }
            }
        }

        // WEM -> Ogg -> float PCM, as SoundEngine decodes it, then to 48 kHz stereo. Null when it does not decode.
        static float[]? Decode(byte[]? wem)
        {
            if (wem == null)
                return null;

            try
            {
                var ogg = WemConverter.ToOgg(wem).WriteData();
                using var reader = new VorbisWaveReader(new MemoryStream(ogg, writable: false));

                ISampleProvider source = reader;
                if (source.WaveFormat.Channels == 1)
                    source = new MonoToStereoSampleProvider(source);
                else if (source.WaveFormat.Channels > 2)
                {
                    var firstTwo = new MultiplexingSampleProvider([source], 2);
                    firstTwo.ConnectInputToOutput(0, 0);
                    firstTwo.ConnectInputToOutput(1, 1);
                    source = firstTwo;
                }
                if (source.WaveFormat.SampleRate != Format.SampleRate)
                    source = new WdlResamplingSampleProvider(source, Format.SampleRate);

                var samples = new List<float>();
                var buffer = new float[Format.SampleRate * Format.Channels];
                int read;
                while ((read = source.Read(buffer, 0, buffer.Length)) > 0)
                    samples.AddRange(new ArraySegment<float>(buffer, 0, read));
                return samples.ToArray();
            }
            catch (Exception)
            {
                return null;
            }
        }

        // One play of a cached source. Each voice has its own position over the shared array.
        sealed class Voice(float[] pcm) : ISampleProvider
        {
            int _position;

            public WaveFormat WaveFormat => Format;

            public int Read(float[] buffer, int offset, int count)
            {
                var n = Math.Min(count, pcm.Length - _position);
                Array.Copy(pcm, _position, buffer, offset, n);
                _position += n;
                return n;
            }
        }
    }
}
