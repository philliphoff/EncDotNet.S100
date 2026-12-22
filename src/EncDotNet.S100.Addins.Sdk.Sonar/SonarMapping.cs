using EncDotNet.S100.Addins.Protocol.Sonar.V1;

namespace EncDotNet.S100.Addins.Sdk.Sonar;

/// <summary>Maps the SDK's sonar records to the <c>sonar.provider.v1</c> messages.</summary>
internal static class SonarMapping
{
    public static void Validate(SonarPing ping)
    {
        ArgumentNullException.ThrowIfNull(ping);
        ArgumentNullException.ThrowIfNull(ping.Returns, nameof(SonarPing.Returns));
        if (!(ping.MaxRangeMetres > 0) || !float.IsFinite(ping.MaxRangeMetres))
        {
            throw new ArgumentOutOfRangeException(nameof(SonarPing.MaxRangeMetres), ping.MaxRangeMetres, "MaxRangeMetres must be more than 0.");
        }

        if (!(ping.SectorWidthDegrees > 0 && ping.SectorWidthDegrees <= 360))
        {
            throw new ArgumentOutOfRangeException(nameof(SonarPing.SectorWidthDegrees), ping.SectorWidthDegrees, "SectorWidthDegrees must be more than 0 and at most 360.");
        }

        var withConfidence = 0;
        foreach (var value in ping.Returns)
        {
            if (!float.IsFinite(value.ForwardMetres) || !float.IsFinite(value.StarboardMetres) || !float.IsFinite(value.DepthMetres))
            {
                throw new ArgumentException("Every distance of a return must be a finite number.", nameof(ping));
            }

            if (value.UncertaintyMetres is { } uncertainty && !(uncertainty >= 0))
            {
                throw new ArgumentException("A return's uncertainty must not be negative.", nameof(ping));
            }

            if (value.Confidence is { } confidence)
            {
                if (!(confidence is >= 0 and <= 1))
                {
                    throw new ArgumentException("A return's confidence must be from 0 to 1.", nameof(ping));
                }

                withConfidence++;
            }
        }

        if (withConfidence != 0 && withConfidence != ping.Returns.Count)
        {
            throw new ArgumentException("Either every return gives its confidence or none does.", nameof(ping));
        }
    }

    public static SonarServerEvent ToEvent(IReadOnlyList<SonarPing> pings, SonarStreamStatusProto? status)
    {
        var evt = new SonarServerEvent { Status = status };
        foreach (var ping in pings)
        {
            evt.Pings.Add(ToProto(ping));
        }

        return evt;
    }

    public static SonarPingProto ToProto(SonarPing ping)
    {
        var proto = new SonarPingProto
        {
            TimestampUnixUs = (ping.Timestamp - DateTimeOffset.UnixEpoch).Ticks / TimeSpan.TicksPerMicrosecond,
            MaxRangeMetres = ping.MaxRangeMetres,
            SectorWidthDeg = ping.SectorWidthDegrees,
        };
        var anyUncertainty = false;
        var anyConfidence = false;
        var anyTarget = false;
        foreach (var value in ping.Returns)
        {
            anyUncertainty |= value.UncertaintyMetres is not null;
            anyConfidence |= value.Confidence is not null;
            anyTarget |= value.IsInWaterTarget;
        }

        foreach (var value in ping.Returns)
        {
            proto.ForwardMetres.Add(value.ForwardMetres);
            proto.StarboardMetres.Add(value.StarboardMetres);
            proto.DepthMetres.Add(value.DepthMetres);
            if (anyUncertainty)
            {
                proto.UncertaintyMetres.Add(value.UncertaintyMetres ?? float.NaN);
            }

            if (anyConfidence)
            {
                proto.Confidence.Add(value.Confidence ?? 0);
            }

            if (anyTarget)
            {
                proto.IsInWaterTarget.Add(value.IsInWaterTarget);
            }
        }

        if (ping.Motion is { } motion)
        {
            var motionProto = new SonarMotionProto();
            if (motion.PitchDegrees is { } pitch)
            {
                motionProto.PitchDeg = pitch;
            }

            if (motion.RollDegrees is { } roll)
            {
                motionProto.RollDeg = roll;
            }

            if (motion.HeaveMetres is { } heave)
            {
                motionProto.HeaveMetres = heave;
            }

            proto.Motion = motionProto;
        }

        return proto;
    }

    public static SonarStreamStatusProto ToProto(SonarProviderState state, string? message) => new()
    {
        State = state switch
        {
            SonarProviderState.Connecting => SonarStreamState.Connecting,
            SonarProviderState.Streaming => SonarStreamState.Streaming,
            SonarProviderState.Error => SonarStreamState.Error,
            _ => throw new ArgumentOutOfRangeException(nameof(state), state, null),
        },
        Message = message ?? string.Empty,
    };
}
