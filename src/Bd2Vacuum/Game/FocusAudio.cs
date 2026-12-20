using FMOD;
using FMOD.Studio;
using FMODUnity;
using UnityEngine;

namespace Bd2Vacuum.Game;

internal sealed class FocusAudio
{
    private float? volume;
    private Bus? mutedBus;
    public bool WaitingForBus { get; private set; }

    public void SetMuted(bool mute)
    {
        WaitingForBus = false;
        if (!mute)
        {
            if (volume is { } saved)
            {
                AudioListener.volume = saved;
                volume = null;
            }
            if (mutedBus is { } bus && RuntimeManager.IsInitialized && bus.isValid())
                Check(bus.setMute(false));
            mutedBus = null;
            return;
        }

        if (volume == null)
        {
            volume = AudioListener.volume;
            AudioListener.volume = 0;
        }
        // 启动时可能先失焦，稍后才加载 FMOD 主总线。
        if (!RuntimeManager.IsInitialized || RuntimeManager.IsSoundDisable)
        {
            WaitingForBus = true;
            return;
        }
        var result = RuntimeManager.StudioSystem.getBus("bus:/", out var master);
        if (result == RESULT.ERR_EVENT_NOTFOUND)
        {
            WaitingForBus = true;
            return;
        }
        Check(result);
        Check(master.getMute(out var muted));
        if (muted) return;
        Check(master.setMute(true));
        mutedBus = master;
    }

    private static void Check(RESULT result)
    {
        if (result != RESULT.OK) throw new InvalidOperationException($"FMOD 主总线静音设置失败 · {result}");
    }
}
