using Jornada.SharedKernel;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Jornada.Infrastructure.Persistence;

/// <summary>Stores a strongly typed id as its <c>uniqueidentifier</c> (05 §13.2). Reading the empty value fails: no row has it.</summary>
/// <typeparam name="TId">The strongly typed id.</typeparam>
public sealed class StronglyTypedIdConverter<TId> : ValueConverter<TId, Guid>
    where TId : struct, IStronglyTypedId<TId>
{
    /// <summary>Creates the converter.</summary>
    public StronglyTypedIdConverter()
        : base(id => id.Value, value => FromGuid(value))
    {
    }

    // An expression tree cannot call a static abstract member of an interface, so the conversion goes through an ordinary method.
    private static TId FromGuid(Guid value) => TId.From(value);
}
