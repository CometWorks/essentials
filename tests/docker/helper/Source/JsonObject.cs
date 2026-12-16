using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using VRageMath;

namespace E2EHelper;

/// <summary>
/// Builds one JSON object as text. Every command reply of the helper is one such object on one
/// line. Numbers are always written with the invariant culture.
/// </summary>
internal sealed class JsonObject
{
    private readonly StringBuilder body = new StringBuilder();

    /// <summary>A reply that starts with "ok":true.</summary>
    public static JsonObject Ok() => new JsonObject().Bool("ok", true);

    /// <summary>A failure reply: "ok":false and the error text.</summary>
    public static JsonObject Fail(string message) =>
        new JsonObject().Bool("ok", false).Str("error", message);

    public JsonObject Raw(string name, string json)
    {
        if (body.Length > 0)
            body.Append(',');
        JsonText.AppendQuoted(body, name);
        body.Append(':').Append(json);
        return this;
    }

    public JsonObject Str(string name, string value) => Raw(name, JsonText.Quote(value));

    public JsonObject Int(string name, long value) =>
        Raw(name, value.ToString(CultureInfo.InvariantCulture));

    public JsonObject Dbl(string name, double value) => Raw(name, JsonText.Number(value));

    public JsonObject Bool(string name, bool value) => Raw(name, value ? "true" : "false");

    public JsonObject Longs(string name, IEnumerable<long> values) =>
        Raw(name, JsonText.ArrayOf(values.Select(v => v.ToString(CultureInfo.InvariantCulture))));

    public JsonObject Strs(string name, IEnumerable<string> values) =>
        Raw(name, JsonText.ArrayOf(values.Select(JsonText.Quote)));

    public JsonObject Objects(string name, IEnumerable<JsonObject> values) =>
        Raw(name, JsonText.ArrayOf(values.Select(v => v.ToString())));

    public JsonObject Vec(string name, Vector3D value) =>
        Raw(
            name,
            JsonText.ArrayOf(
                new[] { value.X, value.Y, value.Z }.Select(JsonText.Number)
            )
        );

    public override string ToString() => "{" + body.ToString() + "}";
}
