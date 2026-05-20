using UnityEditor;
using UnityEngine;
using HauntedPSX.RenderPipelines.PSX.Runtime;

namespace HauntedPSX.RenderPipelines.PSX.Editor
{
    [CustomPropertyDrawer(typeof(MinMaxSliderAttribute))]
    public class MinMaxSliderDrawer : PropertyDrawer
    {
        const float k_FieldWidth = 50f;
        const float k_Gap = 4f;

        public override void OnGUI(Rect position, SerializedProperty property, GUIContent label)
        {
            if (property.propertyType != SerializedPropertyType.Vector2)
            {
                EditorGUI.LabelField(position, label.text, "MinMaxSlider requires a Vector2 field.");
                return;
            }

            var attr = (MinMaxSliderAttribute)attribute;
            Vector2 range = property.vector2Value;
            float min = range.x;
            float max = range.y;

            position = EditorGUI.PrefixLabel(position, label);

            float fieldsWidth = k_FieldWidth * 2f + k_Gap;
            float sliderWidth = Mathf.Max(0f, position.width - fieldsWidth - k_Gap);

            var sliderRect = new Rect(position.x, position.y, sliderWidth, position.height);
            var minFieldRect = new Rect(sliderRect.xMax + k_Gap, position.y, k_FieldWidth, position.height);
            var maxFieldRect = new Rect(minFieldRect.xMax + k_Gap, position.y, k_FieldWidth, position.height);

            EditorGUI.BeginChangeCheck();
            EditorGUI.MinMaxSlider(sliderRect, ref min, ref max, attr.min, attr.max);
            min = EditorGUI.FloatField(minFieldRect, min);
            max = EditorGUI.FloatField(maxFieldRect, max);
            if (EditorGUI.EndChangeCheck())
            {
                min = Mathf.Clamp(min, attr.min, attr.max);
                max = Mathf.Clamp(max, attr.min, attr.max);
                if (min > max) min = max;
                property.vector2Value = new Vector2(min, max);
            }
        }
    }
}
