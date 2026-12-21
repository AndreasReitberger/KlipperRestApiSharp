using AndreasReitberger.API.Moonraker;
using AndreasReitberger.API.Moonraker.Enum;
using AndreasReitberger.API.Moonraker.Models;
using AndreasReitberger.API.Moonraker.SourceGeneration;
using AndreasReitberger.API.Print3dServer.Core.Enums;
using AndreasReitberger.Shared.Core.Utilities;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace MoonrakerSharpWebApi.Test;

public class SystemTextJsonMigrationTests
{
    private static Type[] RegisteredTypes()
    {
        return [.. typeof(MoonrakerClientSourceGenerationContext)
            .GetCustomAttributesData()
            .Where(attribute => attribute.AttributeType == typeof(JsonSerializableAttribute))
            .Select(attribute => attribute.ConstructorArguments[0].Value)
            .OfType<Type>()
            .Distinct()
            .OrderBy(type => type.FullName)];
    }

    private static IEnumerable<TestCaseData> SourceGeneratedTypes()
    {
        return RegisteredTypes()
            .Select(type => new TestCaseData(type).SetName($"SourceGeneratedRoundTrip_{type.Name}"));
    }

    [Test]
    public void EveryJsonModelIsRegisteredForSourceGeneration()
    {
        HashSet<Type> registeredTypes = [.. RegisteredTypes()];

        Type[] missingTypes = [.. typeof(MoonrakerClient).Assembly.GetTypes()
            .Where(type =>
                type.IsClass &&
                type.Namespace?.StartsWith("AndreasReitberger.API.Moonraker.Models", StringComparison.Ordinal) is true &&
                type.GetProperties().Any(property => property.GetCustomAttribute<JsonPropertyNameAttribute>() is not null))
            .Where(type => !registeredTypes.Contains(type))
            .OrderBy(type => type.FullName)];

        Assert.That(missingTypes, Is.Empty, $"Models missing from source generation: {string.Join(", ", missingTypes.Select(type => type.FullName))}");
    }

    [TestCaseSource(nameof(SourceGeneratedTypes))]
    public void EverySourceGeneratedTypeCanRoundTrip(Type type)
    {
        JsonTypeInfo typeInfo = MoonrakerClientSourceGenerationContext.Default.GetTypeInfo(type)
            ?? throw new AssertionException($"No generated JSON metadata for {type.FullName}.");

        string[] jsonPropertyNames = [.. typeInfo.Properties.Select(property => property.Name)];
        foreach (PropertyInfo property in type.GetProperties())
        {
            JsonPropertyNameAttribute? attribute = property.GetCustomAttribute<JsonPropertyNameAttribute>();
            if (attribute is null || property.GetCustomAttribute<JsonIgnoreAttribute>() is not null)
                continue;

            Assert.That(
                jsonPropertyNames,
                Does.Contain(attribute.Name),
                $"JSON name '{attribute.Name}' is missing from {type.FullName}.{property.Name}.");
        }

        object instance = typeInfo.CreateObject?.Invoke()
            ?? JsonSerializer.Deserialize("{}", typeInfo)
            ?? throw new AssertionException($"Could not create an instance of {type.FullName}.");

        string json = JsonSerializer.Serialize(instance, typeInfo);
        object? roundTripped = JsonSerializer.Deserialize(json, typeInfo);

        Assert.That(roundTripped, Is.Not.Null, $"Deserializing {type.FullName} returned null. JSON: {json}");
        Assert.That(type.IsInstanceOfType(roundTripped), Is.True, $"Deserialized type does not match {type.FullName}.");
    }

    [Test]
    public void ClientSerializerSettingsRoundTrip()
    {
        using MoonrakerClient client = new("http://localhost")
        {
            FreeDiskSpace = 1523165212,
            TotalDiskSpace = 65621361616161,
            ServerName = "Test Moonraker server",
        };
        client.SetProxy(true, "https://proxy.example", 447, "test-user", "test-password", true);

        string json = JsonSerializer.Serialize(client, MoonrakerClient.DefaultJsonSerializerSettings);
        MoonrakerClient? roundTripped = JsonSerializer.Deserialize<MoonrakerClient>(
            json,
            MoonrakerClient.DefaultJsonSerializerSettings);

        Assert.That(roundTripped, Is.Not.Null);
        using (Assert.EnterMultipleScope())
        {
            Assert.That(roundTripped!.FreeDiskSpace, Is.EqualTo(client.FreeDiskSpace));
            Assert.That(roundTripped.TotalDiskSpace, Is.EqualTo(client.TotalDiskSpace));
            Assert.That(roundTripped.ServerName, Is.EqualTo(client.ServerName));
        }
    }

    [Test]
    public void EnumMemberValuesUseSystemTextJson()
    {
        KlipperJobItem? job = JsonConvertHelper.ToObject<KlipperJobItem>(
            "{\"status\":\"in_progress\"}",
            context: MoonrakerClientSourceGenerationContext.Default);

        Assert.That(job?.Status, Is.EqualTo(KlipperJobStates.InProgress));

        string serialized = JsonConvertHelper.ToSettingsString(
            job,
            context: MoonrakerClientSourceGenerationContext.Default)
            ?? throw new AssertionException("The job did not serialize.");
        Assert.That(serialized, Does.Contain("\"in_progress\""));

        KlipperStatusJob? status = JsonConvertHelper.ToObject<KlipperStatusJob>(
            "{\"status\":\"completed\"}",
            context: MoonrakerClientSourceGenerationContext.Default);
        Assert.That(status?.State, Is.EqualTo(Print3dJobState.Completed));
    }

    [Test]
    public void PrinterStatusJsonElementIsParsedIntoTypedModels()
    {
        KlipperPrinterStatusRespone? response = JsonConvertHelper.ToObject<KlipperPrinterStatusRespone>(
            "{\"result\":{\"status\":{\"toolhead\":{\"position\":[1,2,3]},\"print_stats\":{\"state\":\"printing\"}}}}",
            context: MoonrakerClientSourceGenerationContext.Default);

        Assert.That(response?.Result?.Status, Is.TypeOf<JsonElement>());
        JsonObject status = MoonrakerClient.GetStatusJsonObject(response?.Result?.Status)
            ?? throw new AssertionException("The printer status was not read as a JSON object.");

        using MoonrakerClient client = new("http://localhost");
        Dictionary<string, object> parsedStatus = client.ParsePrinterObjectStatus(status);

        using (Assert.EnterMultipleScope())
        {
            Assert.That(parsedStatus["toolhead"], Is.InstanceOf<KlipperStatusToolhead>());
            Assert.That(parsedStatus["print_stats"], Is.InstanceOf<KlipperStatusPrintStats>());
            Assert.That(((KlipperStatusPrintStats)parsedStatus["print_stats"]).State, Is.EqualTo(KlipperPrintStates.Printing));
        }
    }
}
