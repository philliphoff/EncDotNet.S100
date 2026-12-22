using Grpc.Core;
using Microsoft.Extensions.Options;

namespace EncDotNet.S100.Addins.Sdk;

/// <summary>
/// Binds an add-in's options from the host's configuration map, as sent in
/// <c>ValidateConfig</c> and in a capability's subscribe command, and validates
/// them. Registered by <see cref="AddinApplicationBuilder.AddOptions{TOptions}"/>.
/// </summary>
/// <typeparam name="TOptions">The options type.</typeparam>
/// <remarks>
/// Binding reports values that are missing or can't be read, and values outside
/// a <see cref="System.ComponentModel.DataAnnotations.RangeAttribute"/> on the
/// property. Then each <see cref="IValidateOptions{TOptions}"/> registered in
/// the add-in's services runs, in registration order.
/// </remarks>
public sealed class AddinOptionsBinder<TOptions>
    where TOptions : class, IAddinOptions<TOptions>
{
    private readonly IValidateOptions<TOptions>[] _validators;

    /// <summary>Creates a binder.</summary>
    /// <param name="validators">The validators to run after binding.</param>
    public AddinOptionsBinder(IEnumerable<IValidateOptions<TOptions>> validators)
    {
        ArgumentNullException.ThrowIfNull(validators);
        _validators = [.. validators];
    }

    /// <summary>Binds and validates options.</summary>
    /// <param name="config">The configuration map.</param>
    /// <returns>The result.</returns>
    public AddinOptionsResult<TOptions> Bind(IReadOnlyDictionary<string, string> config)
    {
        ArgumentNullException.ThrowIfNull(config);
        var errors = new List<string>();
        var value = TOptions.Bind(config, errors);
        if (value is not null && errors.Count == 0)
        {
            foreach (var validator in _validators)
            {
                var result = validator.Validate(Options.DefaultName, value);
                if (result.Failed)
                {
                    errors.AddRange(result.Failures);
                }
            }
        }

        return new AddinOptionsResult<TOptions>(value, errors);
    }

    /// <summary>
    /// Binds and validates options, and throws an <see cref="RpcException"/>
    /// with <see cref="StatusCode.InvalidArgument"/> when they aren't valid, to
    /// end the call that sent them.
    /// </summary>
    /// <param name="config">The configuration map.</param>
    /// <returns>The options.</returns>
    /// <exception cref="RpcException">The options aren't valid.</exception>
    public TOptions BindOrThrow(IReadOnlyDictionary<string, string> config)
    {
        var result = Bind(config);
        if (!result.IsValid)
        {
            throw new RpcException(new Status(StatusCode.InvalidArgument, string.Join(" ", result.Errors)));
        }

        return result.Value;
    }
}
