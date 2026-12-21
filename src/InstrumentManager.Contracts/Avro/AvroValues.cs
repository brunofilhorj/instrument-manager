using System.Collections;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using Avro;
using Avro.Generic;

namespace InstrumentManager.Contracts.Avro;

/// <summary>
/// Converte os records de Contracts para a forma genérica do Apache.Avro e de volta, sem mudar o contrato em C#.
/// Na ida, o schema guia; na volta, o tipo C#. Campo e propriedade casam pelo nome, sem diferenciar caixa.
/// <see cref="JsonElement"/> vira string com o JSON do valor (design da Fase 1, decisão 3).
/// </summary>
public static class AvroValues
{
    public static object? ToAvro(object? value, Schema schema) => value is null
        ? null
        : schema switch
        {
            UnionSchema union => ToAvro(value, NonNullBranch(union)),
            RecordSchema record => ToRecord(value, record),
            ArraySchema array => ((IEnumerable)value).Cast<object?>().Select(item => ToAvro(item, array.ItemSchema)).ToArray(),
            EnumSchema symbols => new GenericEnum(symbols, value.ToString()),
            LogicalSchema logical => ToLogical(value, logical),
            PrimitiveSchema { Tag: Schema.Type.String } when value is Enum => value.ToString(),
            _ => value is JsonElement json ? json.GetRawText() : value,
        };

    public static object? FromAvro(object? value, Type target)
    {
        if (value is null)
            return null;

        var type = Nullable.GetUnderlyingType(target) ?? target;
        return value switch
        {
            GenericRecord record => FromRecord(record, type),
            GenericEnum symbol => Enum.Parse(type, symbol.Value),
            Array items => FromArray(items, ElementTypeOf(type)),
            string json when type == typeof(JsonElement) => ParseJson(json),
            string symbol when type.IsEnum => Enum.Parse(type, symbol),
            DateTime instant when type == typeof(DateTimeOffset) =>
                new DateTimeOffset(DateTime.SpecifyKind(instant, DateTimeKind.Utc)),
            DateTime day when type == typeof(DateOnly) => DateOnly.FromDateTime(day),
            _ => Convert.ChangeType(value, type, CultureInfo.InvariantCulture),
        };
    }

    private static GenericRecord ToRecord(object value, RecordSchema schema)
    {
        var record = new GenericRecord(schema);
        var type = value.GetType();
        foreach (var field in schema.Fields)
        {
            var property = type.GetProperty(field.Name, BindingFlags.Public | BindingFlags.Instance | BindingFlags.IgnoreCase)
                ?? throw new InvalidOperationException($"{type.Name} não tem a propriedade do campo Avro '{field.Name}'.");
            record.Add(field.Name, ToAvro(property.GetValue(value), field.Schema));
        }

        return record;
    }

    /// <summary>
    /// Monta o record pelo construtor primário. Parâmetro sem campo no Avro (schema mais antigo) recebe o padrão do tipo.
    /// </summary>
    private static object FromRecord(GenericRecord record, Type type)
    {
        var constructor = type.GetConstructors().MaxBy(candidate => candidate.GetParameters().Length)
            ?? throw new InvalidOperationException($"{type.Name} não tem construtor público.");
        var arguments = constructor.GetParameters()
            .Select(parameter => ConstructorArgument(record, parameter))
            .ToArray();
        return constructor.Invoke(arguments);
    }

    private static object? ConstructorArgument(GenericRecord record, ParameterInfo parameter)
    {
        var field = record.Schema.Fields.FirstOrDefault(
            candidate => string.Equals(candidate.Name, parameter.Name, StringComparison.OrdinalIgnoreCase));
        if (field is null && parameter.HasDefaultValue)
            return parameter.DefaultValue;

        return FromAvro(field is null ? null : record.GetValue(field.Pos), parameter.ParameterType);
    }

    private static object? FieldValue(GenericRecord record, string name)
    {
        var field = record.Schema.Fields.FirstOrDefault(
            candidate => string.Equals(candidate.Name, name, StringComparison.OrdinalIgnoreCase));
        return field is null ? null : record.GetValue(field.Pos);
    }

    private static Array FromArray(Array items, Type elementType)
    {
        var converted = Array.CreateInstance(elementType, items.Length);
        for (var index = 0; index < items.Length; index++)
            converted.SetValue(FromAvro(items.GetValue(index), elementType), index);
        return converted;
    }

    private static Type ElementTypeOf(Type collection) =>
        collection.IsArray ? collection.GetElementType()! : collection.GetGenericArguments().Single();

    private static object ToLogical(object value, LogicalSchema schema) => value switch
    {
        DateTimeOffset instant => instant.UtcDateTime,
        DateOnly day => day.ToDateTime(TimeOnly.MinValue, DateTimeKind.Utc),
        _ => throw new InvalidOperationException(
            $"Tipo {value.GetType().Name} não mapeia para o tipo lógico '{schema.LogicalTypeName}'."),
    };

    private static Schema NonNullBranch(UnionSchema union) =>
        union.Schemas.Single(branch => branch.Tag != Schema.Type.Null);

    private static JsonElement ParseJson(string json)
    {
        using var document = JsonDocument.Parse(json);
        return document.RootElement.Clone();
    }
}
