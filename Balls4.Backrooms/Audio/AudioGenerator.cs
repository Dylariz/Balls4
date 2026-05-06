using OpenTK.Audio.OpenAL;

namespace Balls4.Backrooms.Audio;

/// <summary>
/// Процедурная генерация звуков: PCM float[] → AL-буферы.
/// Все звуки синтезируются из примитивов, без внешних файлов.
/// </summary>
internal static class AudioGenerator
{
    private const int SampleRate = 44100;

    // ── Примитивы ──────────────────────────────────────────────────────────

    public static float[] WhiteNoise(int sampleRate, float duration, int seed = -1)
    {
        int samples = (int)(sampleRate * duration);
        var data = new float[samples];
        var rng = seed >= 0 ? new Random(seed) : Random.Shared;
        for (int i = 0; i < samples; i++)
            data[i] = (float)(rng.NextDouble() * 2.0 - 1.0) * 0.5f;
        return data;
    }

    public static float[] BrownNoise(int sampleRate, float duration, float coeff = 0.02f, int seed = -1)
    {
        int samples = (int)(sampleRate * duration);
        var data = new float[samples];
        var rng = seed >= 0 ? new Random(seed) : Random.Shared;
        float last = 0f;
        for (int i = 0; i < samples; i++)
        {
            float white = (float)(rng.NextDouble() * 2.0 - 1.0);
            last = (last + coeff * white) / (1f + coeff);
            data[i] = last * 3.5f;
        }

        return data;
    }

    public static float[] BandpassNoise(int sampleRate, float duration, float lowFreq, float highFreq, int seed = -1)
    {
        var noise = WhiteNoise(sampleRate, duration, seed);
        float lowF = 2f * MathF.Sin(MathF.PI * lowFreq / sampleRate);
        float highF = 2f * MathF.Sin(MathF.PI * highFreq / sampleRate);
        float pp = 0f, pq = 0f;
        float hp = 0f;
        for (int i = 0; i < noise.Length; i++)
        {
            pp += lowF * (noise[i] - pp);
            pq += lowF * (pp - pq);
            hp += highF * (pq - hp);
            noise[i] = pq - hp;
        }

        return noise;
    }

    public static float[] LowpassNoise(int sampleRate, float duration, float cutoffFreq, int seed = -1)
    {
        var noise = WhiteNoise(sampleRate, duration, seed);
        float f = 2f * MathF.Sin(MathF.PI * cutoffFreq / sampleRate);
        float p = 0f, q = 0f;
        for (int i = 0; i < noise.Length; i++)
        {
            p += f * (noise[i] - p);
            q += f * (p - q);
            noise[i] = q;
        }

        return noise;
    }

    public static float[] SineDecay(int sampleRate, float freq, float duration, float decay = 10f)
    {
        int samples = (int)(sampleRate * duration);
        var data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            data[i] = MathF.Sin(2f * MathF.PI * freq * t) * MathF.Exp(-decay * t);
        }

        return data;
    }

    public static float[] FreqSweep(int sampleRate, float startFreq, float endFreq, float duration, float decay = 0f)
    {
        int samples = (int)(sampleRate * duration);
        var data = new float[samples];
        float phase = 0f;
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float progress = t / duration;
            float freq = startFreq + (endFreq - startFreq) * progress;
            phase += 2f * MathF.PI * freq / sampleRate;
            float amp = decay > 0 ? MathF.Exp(-decay * t) : 1f;
            data[i] = MathF.Sin(phase) * amp * 0.7f;
        }

        return data;
    }

    public static float[] AMSine(int sampleRate, float freq, float amFreq, float duration)
    {
        int samples = (int)(sampleRate * duration);
        var data = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float carrier = MathF.Sin(2f * MathF.PI * freq * t);
            float mod = 0.5f + 0.5f * MathF.Sin(2f * MathF.PI * amFreq * t);
            data[i] = carrier * mod;
        }

        return data;
    }

    public static float[] HeartbeatCycle(int sampleRate, float bpm, float cycles)
    {
        float beatDur = 60f / bpm;
        float totalDur = beatDur * cycles;
        int samples = (int)(sampleRate * totalDur);
        var data = new float[samples];

        float samplesPerBeat = sampleRate * beatDur;
        float lubEnd = samplesPerBeat * 0.1f;
        float dubStart = samplesPerBeat * 0.2f;
        float dubEnd = samplesPerBeat * 0.3f;

        for (int i = 0; i < samples; i++)
        {
            float pos = i % samplesPerBeat;
            float sample = 0f;
            if (pos < lubEnd)
            {
                float t = pos / lubEnd;
                sample = MathF.Sin(2f * MathF.PI * 50f * i / sampleRate)
                         * MathF.Exp(-30f * t) * 0.8f;
            }
            else if (pos >= dubStart && pos < dubEnd)
            {
                float t = (pos - dubStart) / (dubEnd - dubStart);
                sample = MathF.Sin(2f * MathF.PI * 40f * i / sampleRate)
                         * MathF.Exp(-35f * t) * 0.6f;
            }

            data[i] = sample;
        }

        return data;
    }

    // ── Вспомогательные ───────────────────────────────────────────────────

    public static float[] Mix(float[] a, float gainA, float[] b, float gainB)
    {
        int len = Math.Max(a.Length, b.Length);
        var result = new float[len];
        for (int i = 0; i < len; i++)
        {
            float sa = i < a.Length ? a[i] * gainA : 0f;
            float sb = i < b.Length ? b[i] * gainB : 0f;
            result[i] = sa + sb;
        }

        return result;
    }

    public static float[] ApplyEnvelope(float[] signal, float[] envelope)
    {
        var result = new float[signal.Length];
        for (int i = 0; i < signal.Length; i++)
        {
            float env = i < envelope.Length ? envelope[i] : 0f;
            result[i] = signal[i] * env;
        }

        return result;
    }

    public static float[] Concat(float[] a, float[] b)
    {
        var result = new float[a.Length + b.Length];
        Array.Copy(a, result, a.Length);
        Array.Copy(b, 0, result, a.Length, b.Length);
        return result;
    }

    public static float[] ExpDecay(int sampleRate, float duration, float rate, float attack = 0.005f)
    {
        int samples = (int)(sampleRate * duration);
        var env = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float att = t < attack ? t / attack : 1f;
            env[i] = att * MathF.Exp(-rate * t);
        }

        return env;
    }

    public static float[] AttackDecay(int sampleRate, float duration, float attack, float decayRate)
    {
        int samples = (int)(sampleRate * duration);
        var env = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float att = t < attack ? t / attack : 1f;
            env[i] = att * MathF.Exp(-decayRate * (t - Math.Min(t, attack)));
        }

        return env;
    }

    public static float[] FadeInOut(int sampleRate, float duration, float fadeIn, float fadeOut)
    {
        int samples = (int)(sampleRate * duration);
        var env = new float[samples];
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / sampleRate;
            float fi = t < fadeIn ? t / fadeIn : 1f;
            float fo = t > duration - fadeOut ? (duration - t) / fadeOut : 1f;
            env[i] = fi * fo;
        }

        return env;
    }

    /// <summary>Применяет IIR lowpass in-place (2-pole).</summary>
    public static float[] LowpassFilter(float[] signal, int sampleRate, float cutoffFreq)
    {
        var result = new float[signal.Length];
        float f = 2f * MathF.Sin(MathF.PI * cutoffFreq / sampleRate);
        float p = 0f, q = 0f;
        for (int i = 0; i < signal.Length; i++)
        {
            p += f * (signal[i] - p);
            q += f * (p - q);
            result[i] = q;
        }

        return result;
    }

    /// <summary>Склеивает два сигнала с перекрытием (crossfade).</summary>
    public static float[] ConcatWithOverlap(float[] a, float[] b, int overlapSamples)
    {
        overlapSamples = Math.Min(overlapSamples, Math.Min(a.Length, b.Length));
        var result = new float[a.Length + b.Length - overlapSamples];
        Array.Copy(a, result, a.Length);
        for (int i = 0; i < overlapSamples; i++)
        {
            float t = (float)i / overlapSamples;
            int dstIdx = a.Length - overlapSamples + i;
            result[dstIdx] = a[a.Length - overlapSamples + i] * (1f - t) + b[i] * t;
        }

        Array.Copy(b, overlapSamples, result, a.Length, b.Length - overlapSamples);
        return result;
    }

    /// <summary>Короткий fade-out на хвосте сигнала (убирает щелчок при обрыве).</summary>
    public static float[] TailFade(float[] signal, int sampleRate, float fadeDur = 0.01f)
    {
        int fadeSamples = Math.Min((int)(sampleRate * fadeDur), signal.Length / 2);
        for (int i = 0; i < fadeSamples; i++)
        {
            float t = (float)i / fadeSamples;
            signal[signal.Length - fadeSamples + i] *= 1f - t;
        }

        return signal;
    }

    /// <summary>Бесшовный луп: crossfade хвоста в начало (устраняет щелчок при зацикливании).</summary>
    public static float[] LoopSeam(float[] signal, int crossfadeSamples = 2000)
    {
        crossfadeSamples = Math.Min(crossfadeSamples, signal.Length / 2);
        for (int i = 0; i < crossfadeSamples; i++)
        {
            float t = (float)i / crossfadeSamples;
            float fromEnd = signal[signal.Length - crossfadeSamples + i];
            float fromStart = signal[i];
            signal[signal.Length - crossfadeSamples + i] = fromEnd * (1f - t) + fromStart * t;
        }

        return signal;
    }

    // ── Конвертация PCM → AL-buffer ──────────────────────────────────────

    public static int CreateBuffer(float[] samples)
    {
        var shortData = new short[samples.Length];
        for (int i = 0; i < samples.Length; i++)
            shortData[i] = (short)(Math.Clamp(samples[i], -1f, 1f) * 32767f);

        int buffer = AL.GenBuffer();
        AL.BufferData(buffer, ALFormat.Mono16, shortData, SampleRate);
        return buffer;
    }

    // ── Составные звуки: мяч (моток тряпок — глуховатые, приглушённые) ──

    /// <summary>Приземление мяча: глухой шлепок тряпок. 5 вариантов.</summary>
    public static int GenerateLandingBuffer(int variant)
    {
        int seed = 100 + variant * 7;
        float dur = 0.15f + variant * 0.02f;
        var brown = BrownNoise(SampleRate, dur, 0.06f, seed);
        var sine = SineDecay(SampleRate, 80f + variant * 5f, dur, 20f);
        var mix = Mix(brown, 0.4f, sine, 0.6f);
        var env = ExpDecay(SampleRate, dur, 18f, 0.003f);
        mix = ApplyEnvelope(mix, env);
        mix = LowpassFilter(mix, SampleRate, 800f);
        mix = TailFade(mix, SampleRate);
        return CreateBuffer(mix);
    }

    /// <summary>Пинок мяча: шлепок + толчок. 3 варианта.</summary>
    public static int GenerateKickBuffer(int variant)
    {
        int seed = 200 + variant * 13;
        var whoosh = BandpassNoise(SampleRate, 0.08f, 200f, 800f, seed);
        var whooshEnv = ExpDecay(SampleRate, 0.08f, 25f, 0.002f);
        whoosh = ApplyEnvelope(whoosh, whooshEnv);

        float thudDur = 0.2f;
        var thudSine = SineDecay(SampleRate, 60f, thudDur, 25f);
        var thudBrown = BrownNoise(SampleRate, thudDur, 0.04f, seed + 1);
        var thud = Mix(thudSine, 0.5f, thudBrown, 0.5f);
        var thudEnv = ExpDecay(SampleRate, thudDur, 20f, 0.003f);
        thud = ApplyEnvelope(thud, thudEnv);

        int overlap = (int)(SampleRate * 0.04f);
        var combined = ConcatWithOverlap(whoosh, thud, overlap);
        combined = LowpassFilter(combined, SampleRate, 1000f);
        combined = TailFade(combined, SampleRate);
        return CreateBuffer(combined);
    }

    /// <summary>Катание мяча (петля 3с): ровное тихое шуршание. Бесшовный луп.</summary>
    public static int GenerateRollingBuffer(int variant)
    {
        int seed = 300 + variant * 17;
        float dur = 3f;
        var brown = BrownNoise(SampleRate, dur, 0.04f, seed);
        var band = BandpassNoise(SampleRate, dur, 100f, 600f, seed + 1);
        var mix = Mix(brown, 0.5f, band, 0.35f);
        mix = LowpassFilter(mix, SampleRate, 400f);
        for (int i = 0; i < mix.Length; i++)
            mix[i] *= 0.5f;
        mix = LoopSeam(mix, 4000);
        return CreateBuffer(mix);
    }

    // ── Составные звуки: хоррор ──────────────────────────────────────────

    /// <summary>Близость сущности: низкий гул + коричневый шум, AM.</summary>
    public static int GenerateProximityHumBuffer()
    {
        float dur = 5f;
        var sine = SineDecay(SampleRate, 40f, dur, 0f);
        var brown = BrownNoise(SampleRate, dur, 0.015f, 42);
        var mix = Mix(sine, 0.3f, brown, 0.7f);
        for (int i = 0; i < mix.Length; i++)
        {
            float t = (float)i / SampleRate;
            mix[i] *= 0.7f + 0.3f * MathF.Sin(2f * MathF.PI * 1f * t / dur);
        }

        mix = LowpassFilter(mix, SampleRate, 150f);
        mix = LoopSeam(mix, 4000);
        return CreateBuffer(mix);
    }

    /// <summary>Сердцебиение сущности (луп): lub-dub, 60 BPM.</summary>
    public static int GenerateHeartbeatBuffer()
    {
        var hb = HeartbeatCycle(SampleRate, 60f, 4f);
        hb = LowpassFilter(hb, SampleRate, 120f);
        hb = LoopSeam(hb, 4000);
        return CreateBuffer(hb);
    }

    /// <summary>Шёпот-stinger: короткий резкий шипящий звук.</summary>
    public static int GenerateWhisperStingerBuffer(int variant)
    {
        int seed = 400 + variant * 11;
        float dur = 0.8f;
        var noise = BandpassNoise(SampleRate, dur, 300f, 2500f, seed);
        var env = AttackDecay(SampleRate, dur, 0.05f, 4f);
        noise = ApplyEnvelope(noise, env);

        float pitch = 0.5f + variant * 0.05f;
        int newLen = (int)(noise.Length * pitch);
        var pitched = new float[newLen];
        for (int i = 0; i < newLen; i++)
        {
            float srcIdx = i / pitch;
            int idx0 = (int)srcIdx;
            int idx1 = Math.Min(idx0 + 1, noise.Length - 1);
            float frac = srcIdx - idx0;
            pitched[i] = noise[idx0] * (1f - frac) + noise[idx1] * frac;
        }

        pitched = TailFade(pitched, SampleRate, 0.05f);
        return CreateBuffer(pitched);
    }

    /// <summary>Дрон заряда: нарастающий гул при Charging.</summary>
    public static int GenerateChargingDroneBuffer()
    {
        float dur = 5f;
        var brown = BrownNoise(SampleRate, dur, 0.025f, 77);
        var low = SineDecay(SampleRate, 90f, dur, 0f);
        var mix = Mix(brown, 0.4f, low, 0.35f);
        for (int i = 0; i < mix.Length; i++)
        {
            float t = (float)i / SampleRate;
            mix[i] *= 0.7f + 0.3f * MathF.Sin(2f * MathF.PI * 1f * t / dur);
        }

        mix = LowpassFilter(mix, SampleRate, 250f);
        mix = LoopSeam(mix, 4000);
        return CreateBuffer(mix);
    }

    /// <summary>Jumpscare sting: низкий хаотичный вой, только нарастание, обрыв при exit. +50% громкости.</summary>
    public static int GenerateJumpscareStingBuffer()
    {
        float dur = 10f;
        int samples = (int)(SampleRate * dur);
        var result = new float[samples];

        // Слой 1: Низкий ревущий дрон — два близких тона (биения)
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate;
            float ramp = t < 0.01f ? t / 0.01f : 1f;
            float s1 = MathF.Sin(2f * MathF.PI * 55f * t);
            float s2 = MathF.Sin(2f * MathF.PI * 57f * t);
            float s3 = MathF.Sin(2f * MathF.PI * 82f * t);
            float drone = (s1 * 0.4f + s2 * 0.4f + s3 * 0.2f) * ramp;
            result[i] += drone * 1.05f;
        }

        // Слой 2: Хаотичный рычащий шум
        var growlNoise = BrownNoise(SampleRate, dur, 0.06f, 666);
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate;
            float ramp = t < 0.01f ? t / 0.01f : 1f;
            float mod = 0.5f + 0.3f * MathF.Sin(2f * MathF.PI * 8f * t)
                             + 0.2f * MathF.Sin(2f * MathF.PI * 15.3f * t);
            result[i] += growlNoise[i] * mod * ramp * 0.75f;
        }

        // Слой 3: Резкий шумовой удар 0.08с
        int burstLen = (int)(SampleRate * 0.08f);
        var burst = WhiteNoise(SampleRate, 0.08f, 1337);
        for (int i = 0; i < burstLen && i < samples; i++)
        {
            float t = (float)i / SampleRate;
            result[i] += burst[i] * MathF.Exp(-40f * t) * 1.35f;
        }

        // Слой 4: Суббас 35Hz
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate;
            result[i] += MathF.Sin(2f * MathF.PI * 35f * t) * 0.6f;
        }

        // Слой 5: Прерывистая модуляция в первые 0.4с
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate;
            if (t < 0.4f)
            {
                float st = MathF.Floor(t * 25f * 2f) % 2f;
                result[i] *= st < 1f ? 1f : 0.4f;
            }
        }

        // Слой 6: Нарастание давления — частота ползёт вниз 60→25Hz
        for (int i = 0; i < samples; i++)
        {
            float t = (float)i / SampleRate;
            float freq = MathF.Max(25f, 60f - 35f * (t / dur));
            float sub = MathF.Sin(2f * MathF.PI * freq * t);
            float pressureRamp = Math.Clamp(t / 2f, 0f, 1f);
            result[i] += sub * pressureRamp * 0.45f;
        }

        // Клиппинг
        for (int i = 0; i < samples; i++)
            result[i] = Math.Clamp(result[i], -0.98f, 0.98f);

        return CreateBuffer(result);
    }

    // ── Составные звуки: окружение ───────────────────────────────────────

    /// <summary>Гул лампы: 30Hz гудение с AM-мерцанием. Петля 3с.</summary>
    public static int GenerateLampHumBuffer()
    {
        float dur = 3f;
        var data = new float[(int)(SampleRate * dur)];
        for (int i = 0; i < data.Length; i++)
        {
            float t = (float)i / SampleRate;
            float carrier = MathF.Sin(2f * MathF.PI * 30f * t);
            float flicker = 0.5f + 0.3f * MathF.Sin(2f * MathF.PI * 2f / dur * t)
                                 + 0.2f * MathF.Sin(2f * MathF.PI * 7f / dur * t);
            data[i] = carrier * flicker * 0.15f;
        }

        data = LowpassFilter(data, SampleRate, 200f);
        data = LoopSeam(data, 3000);
        return CreateBuffer(data);
    }

    /// <summary>Капание воды: тяжёлая глухая капля. 4 варианта.</summary>
    public static int GenerateDripBuffer(int variant)
    {
        int seed = 500 + variant * 7;
        float freq = 200f + variant * 40f;
        float dur = 0.6f;
        var sine = SineDecay(SampleRate, freq, dur, 18f);
        var brown = BrownNoise(SampleRate, dur, 0.03f, seed);
        var env = ExpDecay(SampleRate, dur, 12f, 0.001f);
        var noiseEnv = ExpDecay(SampleRate, dur, 25f, 0.001f);
        sine = ApplyEnvelope(sine, env);
        brown = ApplyEnvelope(brown, noiseEnv);
        var mix = Mix(sine, 0.5f, brown, 0.35f);
        mix = LowpassFilter(mix, SampleRate, 800f);
        var echo = new float[mix.Length];
        int echoDelay = (int)(SampleRate * 0.07f);
        for (int i = echoDelay; i < mix.Length; i++)
            echo[i] = mix[i - echoDelay] * 0.25f;
        var echo2 = new float[mix.Length];
        int echo2Delay = (int)(SampleRate * 0.16f);
        for (int i = echo2Delay; i < mix.Length; i++)
            echo2[i] = mix[i - echo2Delay] * 0.1f;
        mix = Mix(mix, 0.75f, echo, 1f);
        mix = Mix(mix, 1f, echo2, 1f);
        mix = TailFade(mix, SampleRate);
        return CreateBuffer(mix);
    }

    /// <summary>Потрескивание: короткий тихий щелчок. 3 варианта.</summary>
    public static int GenerateCrackleBuffer(int variant)
    {
        int seed = 600 + variant * 11;
        float dur = 0.08f + variant * 0.02f;
        var noise = BandpassNoise(SampleRate, dur, 200f, 1500f, seed);
        var brown = BrownNoise(SampleRate, dur, 0.04f, seed + 50);
        var mix = Mix(noise, 0.4f, brown, 0.6f);
        mix = LowpassFilter(mix, SampleRate, 1200f);
        var env = ExpDecay(SampleRate, dur, 40f, 0.001f);
        mix = ApplyEnvelope(mix, env);
        mix = TailFade(mix, SampleRate);
        return CreateBuffer(mix);
    }

    /// <summary>Шаги сущности: тяжёлый глухой удар. 3 варианта.</summary>
    public static int GenerateFootstepBuffer(int variant)
    {
        int seed = 700 + variant * 9;
        float dur = 0.2f;
        var thud = SineDecay(SampleRate, 55f + variant * 5f, dur, 22f);
        var brown = BrownNoise(SampleRate, dur, 0.05f, seed);
        var mix = Mix(thud, 0.5f, brown, 0.4f);
        var env = ExpDecay(SampleRate, dur, 16f, 0.002f);
        mix = ApplyEnvelope(mix, env);
        mix = LowpassFilter(mix, SampleRate, 600f);
        mix = TailFade(mix, SampleRate);
        return CreateBuffer(mix);
    }

    /// <summary>Далёкая дверь: скрип + удар. 2 варианта.</summary>
    public static int GenerateDistantDoorBuffer(int variant)
    {
        int seed = 800 + variant * 13;
        var creak = FreqSweep(SampleRate, 300f, 600f, 0.4f, 3f);
        var slam = SineDecay(SampleRate, 70f, 0.15f, 20f);
        var slamNoise = BrownNoise(SampleRate, 0.15f, 0.04f, seed);
        var slamMix = Mix(slam, 0.6f, slamNoise, 0.3f);

        int overlap = (int)(SampleRate * 0.05f);
        var combined = ConcatWithOverlap(creak, slamMix, overlap);
        combined = LowpassFilter(combined, SampleRate, 1500f);
        for (int i = 0; i < combined.Length; i++)
            combined[i] *= 0.3f;
        combined = TailFade(combined, SampleRate, 0.02f);
        return CreateBuffer(combined);
    }

    // ── Амбиент ──────────────────────────────────────────────────────────

    /// <summary>Амбиентный дрон: глубокий гул Backrooms. Петля 5с.</summary>
    public static int GenerateAmbientDroneBuffer(int variant)
    {
        int seed = 900 + variant * 7;
        float dur = 5f;
        var brown = BrownNoise(SampleRate, dur, 0.015f, seed);
        var low = SineDecay(SampleRate, 35f + variant * 5f, dur, 0f);
        var mid = SineDecay(SampleRate, 70f + variant * 3f, dur, 0f);
        var mix = Mix(brown, 0.6f, low, 0.25f);
        mix = Mix(mix, 1f, mid, 0.1f);
        // AM с периодом кратным dur → бесшовный луп
        for (int i = 0; i < mix.Length; i++)
        {
            float t = (float)i / SampleRate;
            mix[i] *= 0.7f + 0.3f * MathF.Sin(2f * MathF.PI * 1f * t / dur);
        }

        mix = LowpassFilter(mix, SampleRate, 180f);
        mix = LoopSeam(mix, 4000);
        return CreateBuffer(mix);
    }

    /// <summary>Стук в дверь: 2–4 глухих удара разной силы.</summary>
    public static int GenerateWallKnockBuffer(int variant)
    {
        int seed = 950 + variant * 19;
        int knockCount = 2 + variant % 3;
        float knockDur = 0.04f;
        float pauseDur = 0.15f + variant * 0.03f;
        float[] result = [];

        var rng = new Random(seed);
        for (int k = 0; k < knockCount; k++)
        {
            float force = 0.55f + rng.NextSingle() * 0.45f;
            var thud = SineDecay(SampleRate, 80f, knockDur, 60f);
            var body = BrownNoise(SampleRate, knockDur, 0.06f, seed + k);
            var mix = Mix(thud, 0.3f * force, body, 0.5f * force);
            var env = ExpDecay(SampleRate, knockDur, 50f, 0.001f);
            mix = ApplyEnvelope(mix, env);
            mix = LowpassFilter(mix, SampleRate, 350f);
            mix = TailFade(mix, SampleRate);

            if (k > 0)
            {
                var pause = new float[(int)(SampleRate * pauseDur)];
                result = Concat(result, pause);
            }
            result = Concat(result, mix);
        }
        result = TailFade(result, SampleRate, 0.005f);
        return CreateBuffer(result);
    }
}