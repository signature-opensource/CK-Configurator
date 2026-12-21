using CK.Configurator.Catalog;
using System.Text.Json.Nodes;

namespace CK.Configurator.Tests;

/// <summary>
/// The "AppIdentity" configurable singleton of the test catalogs: the shape of CK.AppIdentity's AppIdentityConfiguration
/// (its local party and its remotes are models with slots, a "Defaults" at each level; its tenant domains have their own
/// local party and remotes).
/// </summary>
static class TestAppIdentity
{
    public static TypeAnalysis Type => new()
    {
        FullName = "CK.AppIdentity.AppIdentityConfiguration",
        CSharpName = "AppIdentityConfiguration",
        Singleton = "AppIdentity",
        Configurable = new ConfigurableType( "ConfigurableSingleton", "AppIdentity", false ),
        ConfigurationModel = "CK.AppIdentity.AppIdentityConfiguration",
        // The Address of a remote is a value per deployment ([ConfigurationPerDeployment] of RemotePartyConfiguration).
        PerDeployment = ["Singleton:Remotes:*:Address"],
        ConfigurationSchema = (JsonObject)JsonNode.Parse( """
            {
              "type": "object",
              "properties": {
                "FullName": { "type": "string" },
                "Local": { "$ref": "#/$defs/Local" },
                "Remotes": { "type": "object", "properties": { "Defaults": { "type": "object", "x-ck-defaults": true } }, "additionalProperties": { "$ref": "#/$defs/Remote" } },
                "Tenants": { "type": "object", "properties": { "Defaults": { "type": "object", "x-ck-defaults": true } }, "additionalProperties": { "$ref": "#/$defs/Tenant" } },
                "Defaults": { "type": "object", "x-ck-defaults": true }
              },
              "additionalProperties": false,
              "$defs": {
                "Tenant": { "type": "object", "properties": { "Local": { "$ref": "#/$defs/Local" }, "Remotes": { "type": "object", "properties": { "Defaults": { "type": "object", "x-ck-defaults": true } }, "additionalProperties": { "$ref": "#/$defs/Remote" } }, "Defaults": { "type": "object", "x-ck-defaults": true } }, "additionalProperties": false },
                "Local": { "type": "object", "properties": { "PublicUrl": { "type": "string", "x-ck-noDefaults": true } }, "additionalProperties": { "type": [ "boolean", "object" ] }, "x-ck-slots": [ "Party", "Local" ] },
                "Remote": { "type": "object", "properties": { "Address": { "type": "string" } }, "additionalProperties": { "type": [ "boolean", "object" ] }, "x-ck-slots": [ "Party", "Remote" ] }
              }
            }
            """ )!
    };

    /// <summary>
    /// The schema of the "PartyClient" feature: its clients are the entries of its model, a client is a model with
    /// "Client" slots.
    /// </summary>
    public const string PartyClientSchema = """
        {
          "type": "object",
          "properties": {},
          "additionalProperties": { "$ref": "#/$defs/Client" },
          "x-ck-entries": true,
          "$defs": {
            "Client": { "type": "object", "properties": { "Types": { "anyOf": [ { "type": "array", "items": { "type": "string", "x-ck-format": "typeName" } }, { "type": "string", "x-ck-format": "typeName" } ] }, "ExcludedTypes": { "anyOf": [ { "type": "array", "items": { "type": "string", "x-ck-format": "typeName" } }, { "type": "string", "x-ck-format": "typeName" } ] } }, "additionalProperties": { "type": [ "boolean", "object" ] }, "x-ck-slots": [ "Client" ] }
          }
        }
        """;
}
