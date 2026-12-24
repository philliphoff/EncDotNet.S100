using Microsoft.Extensions.Logging;

namespace EncDotNet.S100.Cli.Infrastructure.Logging;

/// <summary>
/// Masks secrets in an entry's message, structured fields, exception and
/// scopes before the inner logger sees them. An entry without a secret is
/// passed on untouched.
/// </summary>
internal sealed class RedactingLogger : ILogger
{
    private readonly ILogger _inner;
    private readonly SecretRedactor _redactor;

    /// <summary>Wraps a logger.</summary>
    /// <param name="inner">The logger that receives the masked entries.</param>
    /// <param name="redactor">What to mask.</param>
    public RedactingLogger(ILogger inner, SecretRedactor redactor)
    {
        ArgumentNullException.ThrowIfNull(inner);
        ArgumentNullException.ThrowIfNull(redactor);
        _inner = inner;
        _redactor = redactor;
    }

    /// <inheritdoc/>
    public bool IsEnabled(LogLevel logLevel) => _inner.IsEnabled(logLevel);

    /// <inheritdoc/>
    public IDisposable? BeginScope<TState>(TState state)
        where TState : notnull
    {
        if (!_redactor.HasSecrets)
            return _inner.BeginScope(state);

        var text = state.ToString() ?? string.Empty;
        var masked = _redactor.Redact(text);
        var fields = Fields(state, out var changed);
        return changed || !ReferenceEquals(text, masked)
            ? _inner.BeginScope(new MaskedState(masked, fields))
            : _inner.BeginScope(state);
    }

    /// <inheritdoc/>
    public void Log<TState>(
        LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
    {
        ArgumentNullException.ThrowIfNull(formatter);
        if (!_inner.IsEnabled(logLevel))
            return;
        if (!_redactor.HasSecrets)
        {
            _inner.Log(logLevel, eventId, state, exception, formatter);
            return;
        }

        var message = formatter(state, exception);
        var maskedMessage = _redactor.Redact(message);
        var fields = Fields(state, out var fieldsChanged);
        var maskedException = Mask(exception);
        if (!fieldsChanged && ReferenceEquals(message, maskedMessage) && ReferenceEquals(exception, maskedException))
        {
            _inner.Log(logLevel, eventId, state, exception, formatter);
            return;
        }

        _inner.Log(logLevel, eventId, new MaskedState(maskedMessage, fields), maskedException, static (s, _) => s.ToString());
    }

    private Exception? Mask(Exception? exception)
    {
        if (exception is null)
            return null;
        var text = exception.ToString();
        var masked = _redactor.Redact(text);
        return ReferenceEquals(text, masked) ? exception : new MaskedException(_redactor.Redact(exception.Message), masked);
    }

    private KeyValuePair<string, object?>[] Fields(object? state, out bool changed)
    {
        changed = false;
        if (state is not IEnumerable<KeyValuePair<string, object?>> pairs)
            return [];

        var fields = pairs.ToArray();
        for (var i = 0; i < fields.Length; i++)
        {
            var value = fields[i].Value;
            if (value is null || value.GetType().IsPrimitive || value.ToString() is not { } text)
                continue;
            var masked = _redactor.Redact(text);
            if (ReferenceEquals(text, masked))
                continue;
            fields[i] = new(fields[i].Key, masked);
            changed = true;
        }

        return fields;
    }

    /// <summary>A masked entry or scope: its text and its fields.</summary>
    private sealed class MaskedState(string text, IReadOnlyList<KeyValuePair<string, object?>> fields)
        : IReadOnlyList<KeyValuePair<string, object?>>
    {
        public int Count => fields.Count;

        public KeyValuePair<string, object?> this[int index] => fields[index];

        public IEnumerator<KeyValuePair<string, object?>> GetEnumerator() => fields.GetEnumerator();

        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

        public override string ToString() => text;
    }

    /// <summary>Stands in for an exception whose text has a secret.</summary>
    private sealed class MaskedException(string message, string text) : Exception(message)
    {
        public override string ToString() => text;
    }
}
