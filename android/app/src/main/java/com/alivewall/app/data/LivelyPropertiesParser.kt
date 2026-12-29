package com.alivewall.app.data

import org.json.JSONArray
import org.json.JSONObject

object LivelyPropertiesParser {

    fun parse(jsonText: String): List<LivelyProperty> {
        if (jsonText.isBlank()) return emptyList()
        val root = try {
            JSONObject(jsonText)
        } catch (_: Exception) {
            return emptyList()
        }

        val props = mutableListOf<LivelyProperty>()
        val keys = root.keys()
        while (keys.hasNext()) {
            val key = keys.next()
            val obj = root.optJSONObject(key) ?: continue
            val type = obj.optString("type", "").trim().lowercase()
            val text = obj.optString("text", key).ifBlank { key }

            val prop: LivelyProperty? = when (type) {
                "slider" -> {
                    val min = obj.optDouble("min", 0.0).takeIf { it.isFinite() } ?: 0.0
                    val max = obj.optDouble("max", 100.0).takeIf { it.isFinite() } ?: 100.0
                    val safeMax = if (max <= min) min + 1.0 else max
                    val rawVal = obj.optDouble("value", min).takeIf { it.isFinite() } ?: min
                    val step = obj.optDouble("step", 0.0).takeIf { it.isFinite() && it >= 0.0 } ?: 0.0
                    LivelyProperty.SliderProp(
                        key = key,
                        text = text,
                        value = rawVal.coerceIn(min, safeMax),
                        min = min,
                        max = safeMax,
                        step = step
                    )
                }

                "color" -> {
                    val color = normalizeHexColor(obj.optString("value", "#FFFFFF"))
                    LivelyProperty.ColorProp(
                        key = key,
                        text = text,
                        value = color
                    )
                }

                "checkbox" -> {
                    LivelyProperty.CheckboxProp(
                        key = key,
                        text = text,
                        value = obj.optBoolean("value", false)
                    )
                }

                "dropdown" -> {
                    val itemsArr = obj.optJSONArray("items") ?: JSONArray()
                    val items = buildList {
                        for (i in 0 until itemsArr.length()) {
                            add(itemsArr.optString(i, "Option ${i + 1}"))
                        }
                    }
                    if (items.isEmpty()) null
                    else {
                        val idx = obj.optInt("value", 0).coerceIn(0, items.lastIndex)
                        LivelyProperty.DropdownProp(
                            key = key,
                            text = text,
                            value = idx,
                            items = items
                        )
                    }
                }

                "textbox" -> {
                    LivelyProperty.TextboxProp(
                        key = key,
                        text = text,
                        value = obj.optString("value", "")
                    )
                }

                "button" -> {
                    LivelyProperty.ButtonProp(key = key, text = text)
                }

                "label" -> {
                    LivelyProperty.LabelProp(key = key, text = text)
                }

                else -> null
            }

            if (prop != null) props.add(prop)
        }
        return props
    }

    fun applyOverrides(
        defaults: List<LivelyProperty>,
        overridesJson: String?
    ): List<LivelyProperty> {
        if (overridesJson.isNullOrBlank()) return defaults
        val overrides = try {
            JSONObject(overridesJson)
        } catch (_: Exception) {
            return defaults
        }

        return defaults.map { prop ->
            if (!overrides.has(prop.key)) return@map prop
            when (prop) {
                is LivelyProperty.SliderProp -> {
                    val v = overrides.optDouble(prop.key, prop.value)
                    if (v.isFinite()) prop.copy(value = v.coerceIn(prop.min, prop.max)) else prop
                }
                is LivelyProperty.ColorProp -> {
                    val raw = overrides.optString(prop.key, prop.value)
                    prop.copy(value = normalizeHexColor(raw))
                }
                is LivelyProperty.CheckboxProp -> {
                    prop.copy(value = overrides.optBoolean(prop.key, prop.value))
                }
                is LivelyProperty.DropdownProp -> {
                    val idx = overrides.optInt(prop.key, prop.value)
                    prop.copy(value = idx.coerceIn(0, prop.items.lastIndex))
                }
                is LivelyProperty.TextboxProp -> {
                    prop.copy(value = overrides.optString(prop.key, prop.value))
                }
                is LivelyProperty.ButtonProp, is LivelyProperty.LabelProp -> prop
            }
        }
    }

    fun encodeOverrides(props: List<LivelyProperty>): String {
        val obj = JSONObject()
        for (prop in props) {
            when (prop) {
                is LivelyProperty.SliderProp -> obj.put(prop.key, prop.value)
                is LivelyProperty.ColorProp -> obj.put(prop.key, prop.value)
                is LivelyProperty.CheckboxProp -> obj.put(prop.key, prop.value)
                is LivelyProperty.DropdownProp -> obj.put(prop.key, prop.value)
                is LivelyProperty.TextboxProp -> obj.put(prop.key, prop.value)
                is LivelyProperty.ButtonProp, is LivelyProperty.LabelProp -> Unit
            }
        }
        return obj.toString()
    }

    fun toJsLiteral(value: Any?): String {
        return when (value) {
            is Boolean -> if (value) "true" else "false"
            is Int -> value.toString()
            is Long -> value.toString()
            is Float -> if (value.isFinite()) value.toString() else "0"
            is Double -> if (value.isFinite()) value.toString() else "0"
            is String -> JSONObject.quote(value)
            null -> "null"
            else -> JSONObject.quote(value.toString())
        }
    }

    fun buildPropertyUpdateJs(key: String, jsValueLiteral: String): String {
        val quotedKey = JSONObject.quote(key)
        return "(function(){var k=$quotedKey,v=$jsValueLiteral;if(window.__ALIVE_UPDATE_PROP__){window.__ALIVE_UPDATE_PROP__(k,v);}else if(typeof window.livelyPropertyListener==='function'){window.livelyPropertyListener(k,v);}})();"
    }

    fun buildAllPropertiesJs(props: List<LivelyProperty>): String {
        if (props.isEmpty()) return ""
        return props.mapNotNull { prop ->
            when (prop) {
                is LivelyProperty.SliderProp -> buildPropertyUpdateJs(prop.key, toJsLiteral(prop.value))
                is LivelyProperty.ColorProp -> buildPropertyUpdateJs(prop.key, toJsLiteral(prop.value))
                is LivelyProperty.CheckboxProp -> buildPropertyUpdateJs(prop.key, toJsLiteral(prop.value))
                is LivelyProperty.DropdownProp -> buildPropertyUpdateJs(prop.key, toJsLiteral(prop.value))
                is LivelyProperty.TextboxProp -> buildPropertyUpdateJs(prop.key, toJsLiteral(prop.value))
                is LivelyProperty.ButtonProp, is LivelyProperty.LabelProp -> null
            }
        }.joinToString("\n")
    }

    fun normalizeHexColor(raw: String): String {
        val trimmed = raw.trim().removePrefix("#")
        return when {
            trimmed.length == 6 && trimmed.all { it.isHexDigit() } -> "#${trimmed.uppercase()}"
            trimmed.length == 8 && trimmed.all { it.isHexDigit() } -> "#${trimmed.substring(2).uppercase()}"
            trimmed.length == 3 && trimmed.all { it.isHexDigit() } -> {
                val expanded = trimmed.map { "$it$it" }.joinToString("")
                "#${expanded.uppercase()}"
            }
            else -> "#FFFFFF"
        }
    }

    private fun Char.isHexDigit(): Boolean =
        this in '0'..'9' || this in 'a'..'f' || this in 'A'..'F'
}
