using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Crm.Infrastructure;

// Los CHECK de la base esperan 'active' y no 'Active' (ver EnumCheck): el texto de la base manda.
internal sealed class LowercaseEnumConverter<TEnum>() : ValueConverter<TEnum, string>(
    value => value.ToString().ToLowerInvariant(),
    text => Enum.Parse<TEnum>(text, true))
    where TEnum : struct, Enum;
