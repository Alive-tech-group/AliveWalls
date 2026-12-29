package com.alivewall.app

import com.alivewall.app.data.LivelyPropertiesParser
import com.alivewall.app.data.LivelyProperty
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Test

class LivelyPropertiesParserTest {

    @Test
    fun parsesAllSupportedPropertyTypes() {
        val json = """
            {
              "speed": { "type": "slider", "text": "Speed", "value": 1.5, "min": 0.5, "max": 3.0, "step": 0.1 },
              "tint": { "type": "color", "text": "Tint", "value": "#0af" },
              "glow": { "type": "checkbox", "text": "Glow", "value": true },
              "mode": { "type": "dropdown", "text": "Mode", "value": 1, "items": ["A", "B", "C"] },
              "title": { "type": "textbox", "text": "Label", "value": "Hello \"World\"" },
              "reset": { "type": "button", "text": "Trigger" },
              "note": { "type": "label", "text": "Info" },
              "unknownThing": { "type": "unsupported", "text": "Skip" }
            }
        """.trimIndent()

        val props = LivelyPropertiesParser.parse(json)
        assertEquals(7, props.size)

        val byKey = props.associateBy { it.key }
        val speed = byKey["speed"] as LivelyProperty.SliderProp
        assertEquals(1.5, speed.value, 0.001)
        assertEquals(0.5, speed.min, 0.001)

        val tint = byKey["tint"] as LivelyProperty.ColorProp
        assertEquals("#00AAFF", tint.value)

        val glow = byKey["glow"] as LivelyProperty.CheckboxProp
        assertTrue(glow.value)

        val mode = byKey["mode"] as LivelyProperty.DropdownProp
        assertEquals(1, mode.value)
        assertEquals(3, mode.items.size)

        val title = byKey["title"] as LivelyProperty.TextboxProp
        assertEquals("Hello \"World\"", title.value)

        assertTrue(byKey["reset"] is LivelyProperty.ButtonProp)
        assertTrue(byKey["note"] is LivelyProperty.LabelProp)
    }

    @Test
    fun mergesOverridesAndClampsBounds() {
        val defaults = LivelyPropertiesParser.parse(
            """
            {
              "speed": { "type": "slider", "text": "Speed", "value": 1.0, "min": 0.0, "max": 2.0, "step": 0.1 },
              "mode": { "type": "dropdown", "text": "Mode", "value": 0, "items": ["One", "Two"] },
              "glow": { "type": "checkbox", "text": "Glow", "value": false }
            }
            """.trimIndent()
        )
        val merged = LivelyPropertiesParser.applyOverrides(
            defaults,
            """{"speed": 99.0, "mode": 5, "glow": true}"""
        )

        val byKey = merged.associateBy { it.key }
        assertEquals(2.0, (byKey["speed"] as LivelyProperty.SliderProp).value, 0.001)
        assertEquals(1, (byKey["mode"] as LivelyProperty.DropdownProp).value)
        assertTrue((byKey["glow"] as LivelyProperty.CheckboxProp).value)
    }

    @Test
    fun handlesMalformedJsonSafely() {
        assertTrue(LivelyPropertiesParser.parse("{bad json").isEmpty())
        assertTrue(LivelyPropertiesParser.parse("").isEmpty())
    }

    @Test
    fun escapesJsLiteralsCorrectly() {
        assertEquals("true", LivelyPropertiesParser.toJsLiteral(true))
        assertEquals("42", LivelyPropertiesParser.toJsLiteral(42))
        assertEquals("\"hi\\\"there\"", LivelyPropertiesParser.toJsLiteral("hi\"there"))
        val js = LivelyPropertiesParser.buildPropertyUpdateJs("label", LivelyPropertiesParser.toJsLiteral("a'b"))
        assertTrue(js.contains("livelyPropertyListener"))
    }
}
