using System.Text.Json.Nodes;
using Shouldly;

namespace Jornada.IntegrationTests.Tst050;

/// <summary>
/// How the generator of TST-050 reads the ids of an operation (07 §2.4: "IDs en ruta o cuerpo"), over a synthetic document with every shape the contract
/// may use: an id named <c>id</c>, a UUID, a list of ids in the query and in the body, a parameter declared by <c>$ref</c> with its schema by
/// <c>$ref</c>, ids nested in objects and in lists, behind <c>$ref</c> and <c>allOf</c>, a numeric id and a schema that refers to itself. No host
/// and no database.
/// </summary>
public sealed class ApiOperationTests
{
    private const string Document = """
        {
          "paths": {
            "/api/v1/things/{id}/items/{itemId}": {
              "post": {
                "operationId": "Things_Do",
                "parameters": [
                  { "name": "id", "in": "path", "required": true, "schema": { "type": "string" } },
                  { "name": "itemId", "in": "path", "required": true, "schema": { "type": "string", "format": "uuid" } },
                  { "name": "employeeIds", "in": "query", "schema": { "type": "array", "items": { "type": "string" } } },
                  { "name": "page", "in": "query", "schema": { "type": "integer" } },
                  { "name": "reason", "in": "query", "schema": { "type": "string" } },
                  { "$ref": "#/components/parameters/PunchId" },
                  { "$ref": "#/components/parameters/Csrf" }
                ],
                "requestBody": { "content": { "application/json": { "schema": { "$ref": "#/components/schemas/Body" } } } }
              }
            }
          },
          "components": {
            "parameters": {
              "PunchId": { "name": "punchId", "in": "query", "schema": { "$ref": "#/components/schemas/Uuid" } },
              "Csrf": { "name": "X-CSRF", "in": "header", "schema": { "type": "string", "const": "1" } }
            },
            "schemas": {
              "Uuid": { "type": "string", "format": "uuid" },
              "Body": {
                "allOf": [
                  { "$ref": "#/components/schemas/Base" },
                  {
                    "type": "object",
                    "properties": {
                      "workSiteIds": { "type": "array", "items": { "type": "string" } },
                      "entries": { "type": "array", "items": { "$ref": "#/components/schemas/Entry" } },
                      "target": { "type": "object", "properties": { "employeeId": { "type": ["null", "string"] } } },
                      "legacyId": { "type": "integer" },
                      "reason": { "type": "string" },
                      "paid": { "type": "boolean" },
                      "validity": { "type": "object", "properties": { "from": { "type": "string", "format": "date" } } }
                    }
                  }
                ]
              },
              "Base": { "type": "object", "properties": { "tenantId": { "type": "string" }, "parent": { "$ref": "#/components/schemas/Base" } } },
              "Entry": { "type": "object", "properties": { "punchId": { "type": "string", "format": "uuid" }, "note": { "type": "string" } } }
            }
          }
        }
        """;

    private static readonly ApiOperation Operation = ApiOperation.Parse(JsonNode.Parse(Document)!.AsObject()).Single();

    [Fact]
    public void TST_050_the_generator_finds_every_id_of_the_path_the_query_and_the_body_at_any_depth()
    {
        Operation.Ids.ShouldBe(
            [
                new ApiId(ApiIdLocation.Path, "id"),
                new ApiId(ApiIdLocation.Path, "itemId"),
                new ApiId(ApiIdLocation.Query, "employeeIds"),
                new ApiId(ApiIdLocation.Query, "punchId"),
                new ApiId(ApiIdLocation.Body, "tenantId"),
                new ApiId(ApiIdLocation.Body, "workSiteIds[]"),
                new ApiId(ApiIdLocation.Body, "entries[].punchId"),
                new ApiId(ApiIdLocation.Body, "target.employeeId"),
                new ApiId(ApiIdLocation.Body, "legacyId"),
            ],
            ignoreOrder: true);
        Operation.Csrf.ShouldBeTrue();
    }

    [Fact]
    public void The_path_and_the_query_carry_the_values_of_their_ids()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal) { ["id"] = "a b", ["itemId"] = "c", ["employeeIds"] = "d", ["punchId"] = "e" };

        Operation.PathWith(values).ShouldBe("/api/v1/things/a%20b/items/c?employeeIds=d&punchId=e");
        Should.Throw<InvalidOperationException>(() => Operation.PathWith(new Dictionary<string, string>(StringComparer.Ordinal) { ["id"] = "a" }));
    }

    [Fact]
    public void A_body_must_carry_every_id_it_was_given_wherever_it_is()
    {
        var ids = Operation.Ids.Where(static id => id.Location == ApiIdLocation.Body).ToDictionary(static id => id.Name, static _ => "B", StringComparer.Ordinal);
        var body = JsonNode.Parse("""
            { "tenantId": "B", "workSiteIds": ["B", "B"], "entries": [{ "punchId": "B" }], "target": { "employeeId": "B" }, "legacyId": "B", "reason": "x" }
            """);

        Operation.MissingBodyIds(body, ids).ShouldBeEmpty();
        body!["workSiteIds"]!.AsArray().Add("A");
        body["target"] = new JsonObject();
        Operation.MissingBodyIds(body, ids).ShouldBe(["workSiteIds[]", "target.employeeId"], ignoreOrder: true, "an id of A in the list, and an id that is not there");
        Operation.MissingBodyIds(null, ids).Count().ShouldBe(5);
    }
}
