using System;
using System.Reflection;
using HarmonyLib;
using UnityEngine;

namespace VehicleLamp
{
    internal static class Patcher
    {
        private const string Id = "equalp.vehiclelamp";
        private static bool installed;

        internal static void Install()
        {
            if (installed) return;
            try
            {
                var args = new Type[] { typeof(RenderManager.CameraInfo), typeof(VehicleInfo),
                    typeof(Vector3), typeof(Quaternion), typeof(Vector3), typeof(Vector4),
                    typeof(Vector4), typeof(Vector3), typeof(float), typeof(Color), typeof(Vehicle.Flags),
                    typeof(Vehicle.Flags2), typeof(int), typeof(InstanceID), typeof(bool), typeof(bool) };
                MethodInfo target = typeof(Vehicle).GetMethod("RenderInstance",
                    BindingFlags.Static | BindingFlags.NonPublic | BindingFlags.Public, null, args, null);
                if (target == null) throw new MissingMethodException("Vehicle.RenderInstance (CS1 1.17)");
                Harmony harmony=new Harmony(Id);
                harmony.Patch(target, prefix: new HarmonyMethod(typeof(Patcher), "Prefix"));
                installed = true;
                // Optional batching. The direct render path still works without this hook.
                try
                {
                    MethodInfo end=typeof(VehicleManager).GetMethod("EndRenderingImpl",
                        BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic |
                        BindingFlags.DeclaredOnly,null,new Type[]{typeof(RenderManager.CameraInfo)},null);
                    if(end==null) throw new MissingMethodException("VehicleManager.EndRenderingImpl");
                    harmony.Patch(end,prefix:new HarmonyMethod(typeof(Patcher),"BeginVehicles"),
                                      postfix:new HarmonyMethod(typeof(Patcher),"EndVehicles"));
                }
                catch(Exception ex) { Debug.LogWarning("[VehicleLamp] Direct drawing fallback: "+ex.Message); }
                Debug.Log("[VehicleLamp] 2.7 beta - RenderInstance patched");
            }
            catch (Exception e) { Debug.LogError("[VehicleLamp] Patch failed: " + e); }
        }

        internal static void Remove()
        {
            if (!installed) return;
            new Harmony(Id).UnpatchAll(Id);
            installed = false;
        }

        private static void BeginVehicles(RenderManager.CameraInfo __0) { DistantLamps.Begin(__0); }
        private static void EndVehicles() { DistantLamps.End(); }

        // No frame-buffer rewrite. Only the lightState argument of this draw can change.
        private static void Prefix(RenderManager.CameraInfo cameraInfo, VehicleInfo info,
            Vector3 position, Quaternion rotation, Vector3 swayPosition, ref Vector4 lightState,
            Vector3 velocity, float acceleration, Vehicle.Flags flags, InstanceID id, bool overground)
        {
            if (!LampRenderer.Active || !overground || id.Vehicle == 0) return;
            try
            {
                Vector4 state = lightState;
                LampRenderer.Draw(cameraInfo, info, position, rotation, swayPosition, ref state,
                    velocity, acceleration, flags, id.Vehicle);
                lightState = state;
            }
            catch (Exception e) { LampRenderer.Report(e); }
        }
    }
}
