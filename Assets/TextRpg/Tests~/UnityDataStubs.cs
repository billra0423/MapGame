// Asset base types/Inspector attributes are stubbed and JsonUtility uses a .NET
// substitute here. Game rules come directly from Runtime/*.cs. Real Unity JSON,
// asset references, controller lifecycle and UI are covered by Editor checks.
using System;
namespace UnityEngine
{
    public static class JsonUtility
    {
        private static readonly System.Text.Json.JsonSerializerOptions Options = new System.Text.Json.JsonSerializerOptions { IncludeFields = true };
        public static string ToJson(object value, bool prettyPrint = false)
            => System.Text.Json.JsonSerializer.Serialize(value, value.GetType(), new System.Text.Json.JsonSerializerOptions(Options) { WriteIndented = prettyPrint });
        public static T FromJson<T>(string value)
        {
            try { return System.Text.Json.JsonSerializer.Deserialize<T>(value, Options); }
            catch (System.Text.Json.JsonException ex) { throw new ArgumentException(ex.Message, ex); }
        }
    }
    public class ScriptableObject { }
    public class Sprite { }
    public sealed class SerializeField : Attribute { }
    public sealed class SerializeReference : Attribute { }
    public sealed class HeaderAttribute : Attribute { public HeaderAttribute(string value) { } }
    public sealed class HideInInspector : Attribute { }
    public sealed class MinAttribute : Attribute { public MinAttribute(float value) { } }
    public sealed class RangeAttribute : Attribute { public RangeAttribute(float min, float max) { } }
    public sealed class TextAreaAttribute : Attribute
    {
        public TextAreaAttribute() { }
        public TextAreaAttribute(int min, int max) { }
    }
    public sealed class TooltipAttribute : Attribute { public TooltipAttribute(string text) { } }
    public sealed class CreateAssetMenuAttribute : Attribute { public string menuName, fileName; }
}
