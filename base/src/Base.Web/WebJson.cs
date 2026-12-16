using System.Text.Json.Serialization;
using Base.Web.Auth;

namespace Base.Web;

/// <summary>JSON of the base's own endpoints (health, about, the error shape of a door) without reflection: every type they send stands here.</summary>
[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(ErrorBody))]
[JsonSerializable(typeof(Health))]
[JsonSerializable(typeof(HealthCheck))]
[JsonSerializable(typeof(About))]
[JsonSerializable(typeof(EmbedInfo))]
[JsonSerializable(typeof(ConnectInfo))]
[JsonSerializable(typeof(Base.Web.Desk.WidgetAbout))]
internal sealed partial class WebJson : JsonSerializerContext;
