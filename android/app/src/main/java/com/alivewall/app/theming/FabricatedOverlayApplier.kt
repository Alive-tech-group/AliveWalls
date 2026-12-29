package com.alivewall.app.theming

import android.annotation.SuppressLint
import android.os.Build
import android.os.IBinder
import android.util.TypedValue

/**
 * Shared clean-room Android 12–16 FabricatedOverlay applier used inside UID 0 processes
 * (both `AliveRootOverlayService` via libsu RootService AND `ShizukuShellService` when Shizuku runs as Root).
 *
 * Handles:
 * - Android 12–13 3-arg `FabricatedOverlay.Builder.setResourceValue(name, type, value)`
 * - Android 14–16 4-arg `FabricatedOverlay.Builder.setResourceValue(name, type, value, configuration)`
 * - Multi-profile enablement (user 0 + Dual Messenger / Work profiles on Samsung One UI)
 * - `setHighestPriority` + `invalidateCachesForOverlay` so Material You apps & widgets repaint immediately
 */
object FabricatedOverlayApplier {

    // MUST be "android" for UID 0 Root/Shizuku-Root commits — OverlayManagerService rejects
    // app package names as owningPackage from UID 0 with SecurityException!
    const val OVERLAY_OWNER = "android"
    const val OVERLAY_NAME = "com.alivewall.app_dynamic_theme"
    private const val TARGET_ANDROID = "android"
    private const val FULL_OVERLAY_ID = "$OVERLAY_OWNER:$OVERLAY_NAME"

    @SuppressLint("PrivateApi")
    fun apply(resourceNames: Array<out String>, argbColors: IntArray): String {
        if (resourceNames.size != argbColors.size || resourceNames.isEmpty()) {
            return "ERR:INVALID_ARGS"
        }
        return try {
            val serviceManagerClass = Class.forName("android.os.ServiceManager")
            val getService = serviceManagerClass.getMethod("getService", String::class.java)
            val overlayBinder = getService.invoke(null, "overlay") as? IBinder
                ?: return "ERR:NO_OVERLAY_SERVICE"

            val iomStubClass = Class.forName("android.content.om.IOverlayManager\$Stub")
            val iom = iomStubClass.getMethod("asInterface", IBinder::class.java).invoke(null, overlayBinder)
                ?: return "ERR:NO_IOM"

            val fabClass = Class.forName("android.content.om.FabricatedOverlay")
            val fabBuilderClass = Class.forName("android.content.om.FabricatedOverlay\$Builder")
            val builderCtor = fabBuilderClass.getConstructor(String::class.java, String::class.java, String::class.java)
            val fabBuilder = builderCtor.newInstance(OVERLAY_OWNER, OVERLAY_NAME, TARGET_ANDROID)

            // Prefer 3-arg setResourceValue(name, type, value) (works on Android 12-16 for default config),
            // falling back to 4-arg (name, type, value, null) if only 4-arg exists.
            val setRes3 = runCatching {
                fabBuilderClass.getMethod(
                    "setResourceValue",
                    String::class.java,
                    Int::class.javaPrimitiveType,
                    Int::class.javaPrimitiveType
                )
            }.getOrNull()

            val setRes4 = if (setRes3 == null) {
                fabBuilderClass.getMethod(
                    "setResourceValue",
                    String::class.java,
                    Int::class.javaPrimitiveType,
                    Int::class.javaPrimitiveType,
                    String::class.java
                )
            } else null

            var appliedCount = 0
            for (i in resourceNames.indices) {
                val resName = resourceNames[i]
                // Skip Android 14+ semantic tokens on Android 12/13 so idmap2 never rejects unknown resources
                if (Build.VERSION.SDK_INT < 34 && !resName.contains("system_accent") && !resName.contains("system_neutral")) {
                    continue
                }
                runCatching {
                    if (setRes3 != null) {
                        setRes3.invoke(fabBuilder, resName, TypedValue.TYPE_INT_COLOR_ARGB8, argbColors[i])
                    } else {
                        setRes4!!.invoke(fabBuilder, resName, TypedValue.TYPE_INT_COLOR_ARGB8, argbColors[i], null)
                    }
                    appliedCount++
                }
            }

            val fabOverlay = fabBuilderClass.getMethod("build").invoke(fabBuilder)
            val overlayId = fabClass.getMethod("getIdentifier").invoke(fabOverlay)
            val overlayIdClass = Class.forName("android.content.om.OverlayIdentifier")

            val userIds = resolveActiveUserIds(serviceManagerClass, getService)

            val txBuilderClass = Class.forName("android.content.om.OverlayManagerTransaction\$Builder")
            val txClass = Class.forName("android.content.om.OverlayManagerTransaction")
            val commitMethod = iom.javaClass.getMethod("commit", txClass)
            val registerMethod = txBuilderClass.getMethod("registerFabricatedOverlay", fabClass)
            val setEnabledMethod = txBuilderClass.getMethod(
                "setEnabled",
                overlayIdClass,
                Boolean::class.javaPrimitiveType,
                Int::class.javaPrimitiveType
            )

            fun commitRegisterAndEnable() {
                val txBuilder = txBuilderClass.getConstructor().newInstance()
                registerMethod.invoke(txBuilder, fabOverlay)
                for (uid in userIds) {
                    runCatching { setEnabledMethod.invoke(txBuilder, overlayId, true, uid) }
                }
                val tx = txBuilderClass.getMethod("build").invoke(txBuilder)
                commitMethod.invoke(iom, tx)
            }

            commitRegisterAndEnable()

            // Verify overlay is enabled on user 0; if first-time registration left it disabled, commit once more
            val isEnabled = runCatching {
                val info = iom.javaClass.getMethod(
                    "getOverlayInfoByIdentifier",
                    overlayIdClass,
                    Int::class.javaPrimitiveType
                ).invoke(iom, overlayId, 0)
                info?.javaClass?.getMethod("isEnabled")?.invoke(info) as? Boolean ?: false
            }.getOrDefault(false)
            if (!isEnabled) {
                commitRegisterAndEnable()
            }

            // Promote to highest priority & invalidate caches across all profiles so widgets/apps redraw instantly
            val setHighestMethod = runCatching {
                iom.javaClass.getMethod("setHighestPriority", String::class.java, Int::class.javaPrimitiveType)
            }.getOrNull()
            val invalidateMethod = runCatching {
                iom.javaClass.getMethod("invalidateCachesForOverlay", String::class.java, Int::class.javaPrimitiveType)
            }.getOrNull()

            for (uid in userIds) {
                runCatching { setHighestMethod?.invoke(iom, FULL_OVERLAY_ID, uid) }
                runCatching { invalidateMethod?.invoke(iom, FULL_OVERLAY_ID, uid) }
            }

            "OK:FABRICATED_${appliedCount}_U${userIds.size}"
        } catch (t: Throwable) {
            val cause = t.cause ?: t
            "ERR:${cause.javaClass.simpleName}:${cause.message ?: "FABRICATE_FAILED"}"
        }
    }

    @SuppressLint("PrivateApi")
    fun clear(): String {
        return try {
            val serviceManagerClass = Class.forName("android.os.ServiceManager")
            val getService = serviceManagerClass.getMethod("getService", String::class.java)
            val overlayBinder = getService.invoke(null, "overlay") as? IBinder
                ?: return "ERR:NO_OVERLAY_SERVICE"
            val iom = Class.forName("android.content.om.IOverlayManager\$Stub")
                .getMethod("asInterface", IBinder::class.java)
                .invoke(null, overlayBinder) ?: return "ERR:NO_IOM"

            val overlayIdClass = Class.forName("android.content.om.OverlayIdentifier")
            val overlayId = overlayIdClass.getConstructor(String::class.java, String::class.java)
                .newInstance(OVERLAY_OWNER, OVERLAY_NAME)

            val txBuilderClass = Class.forName("android.content.om.OverlayManagerTransaction\$Builder")
            val txBuilder = txBuilderClass.getConstructor().newInstance()
            txBuilderClass.getMethod("unregisterFabricatedOverlay", overlayIdClass).invoke(txBuilder, overlayId)
            val tx = txBuilderClass.getMethod("build").invoke(txBuilder)
            val txClass = Class.forName("android.content.om.OverlayManagerTransaction")
            iom.javaClass.getMethod("commit", txClass).invoke(iom, tx)
            "OK:CLEARED"
        } catch (t: Throwable) {
            "ERR:${(t.cause ?: t).message ?: "CLEAR_FAILED"}"
        }
    }

    @SuppressLint("PrivateApi")
    private fun resolveActiveUserIds(
        serviceManagerClass: Class<*>,
        getService: java.lang.reflect.Method
    ): List<Int> {
        val ids = LinkedHashSet<Int>()
        ids.add(0)
        runCatching {
            val userBinder = getService.invoke(null, "user") as? IBinder ?: return@runCatching
            val ium = Class.forName("android.os.IUserManager\$Stub")
                .getMethod("asInterface", IBinder::class.java)
                .invoke(null, userBinder) ?: return@runCatching
            val getProfiles = ium.javaClass.methods.firstOrNull { m ->
                m.name == "getProfiles" && m.parameterTypes.size == 2 &&
                    m.parameterTypes[0] == Int::class.javaPrimitiveType
            } ?: return@runCatching
            val profiles = getProfiles.invoke(ium, 0, true) as? List<*> ?: return@runCatching
            for (info in profiles) {
                if (info == null) continue
                val idField = runCatching { info.javaClass.getField("id").getInt(info) }.getOrNull()
                if (idField != null && idField >= 0) ids.add(idField)
            }
        }
        return ids.toList()
    }
}
