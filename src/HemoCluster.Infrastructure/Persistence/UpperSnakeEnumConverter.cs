using System.Text.Json;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace HemoCluster.Infrastructure.Persistence;

// status columns are text with check constraints, e.g. ReviewRequired <-> REVIEW_REQUIRED
internal sealed class UpperSnakeEnumConverter<TEnum>() : ValueConverter<TEnum, string>(
    value => JsonNamingPolicy.SnakeCaseUpper.ConvertName(value.ToString()),
    text => Enum.Parse<TEnum>(text.Replace("_", ""), true))
    where TEnum : struct, Enum;
