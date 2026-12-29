using System.Reflection;
using CitiesHarmony.API;
using ICities;

[assembly: AssemblyTitle("Vehicle Lamp")]
[assembly: AssemblyVersion("2.7.0.0")]
[assembly: AssemblyFileVersion("2.7.0.0")]

namespace VehicleLamp
{
    public sealed class VehicleLampMod : IUserMod
    {
        public string Name { get { return "Vehicle Lamp"; } }
        public string Description { get { return "Road vehicle tail, stop and customizable indicators (2.7 beta)."; } }
        private static bool enabled;

        public void OnSettingsUI(UIHelperBase helper) { LampOptions.Build(helper); }

        public void OnEnabled()
        {
            enabled = true;
            HarmonyHelper.DoOnHarmonyReady(delegate { if (enabled) Patcher.Install(); });
        }

        public void OnDisabled()
        {
            enabled = false;
            LampRenderer.Close();
            if (HarmonyHelper.IsHarmonyInstalled) Patcher.Remove();
        }
    }

    public sealed class VehicleLampLoading : LoadingExtensionBase
    {
        public override void OnLevelLoaded(LoadMode mode)
        {
            if (mode == LoadMode.NewGame || mode == LoadMode.LoadGame ||
                mode == LoadMode.NewGameFromScenario) LampRenderer.Open();
        }

        public override void OnLevelUnloading() { LampRenderer.Close(); }
        public override void OnReleased() { LampRenderer.Close(); }
    }

    public sealed class VehicleLampUpdate : ThreadingExtensionBase
    {
        // ICities calls OnUpdate on the main thread. GPU readback stays out of RenderInstance.
        public override void OnUpdate(float realTimeDelta, float simulationTimeDelta)
        {
            LampRenderer.PrepareOne();
        }
    }
}
