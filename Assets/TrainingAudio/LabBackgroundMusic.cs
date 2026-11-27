using UnityEngine;

namespace TrainingAudio
{
    // The same quiet, streaming loop used by B1; voice and scan feedback take priority.
    [DefaultExecutionOrder(50)]
    [DisallowMultipleComponent]
    public sealed class LabBackgroundMusic : MonoBehaviour
    {
        AudioSource music;
        AudioSource[] voices;
        bool focused = true, paused;

        public static void Attach(GameObject owner, params AudioSource[] narration)
        {
            var player = owner.GetComponent<LabBackgroundMusic>();
            if (player == null) player = owner.AddComponent<LabBackgroundMusic>();
            player.voices = narration;
            if (player.music != null) return;
            var clip = Resources.Load<AudioClip>("TrainingAudio/Lab_Ambience");
            if (clip == null) { Debug.LogWarning("Laboratory ambience clip is missing.", owner); return; }
            var audio = new GameObject("Quiet laboratory music");
            audio.transform.SetParent(owner.transform, false);
            player.music = audio.AddComponent<AudioSource>();
            player.music.playOnAwake = false;
            player.music.clip = clip;
            player.music.loop = true;
            player.music.spatialBlend = 0;
            player.music.volume = 0;
            player.music.priority = 200;
            player.music.bypassReverbZones = true;
            player.focused = Application.isFocused;
            player.RefreshPlayback();
        }

        void Update()
        {
            if (music == null || !focused || paused) return;
            bool speaking = false;
            if (voices != null)
                foreach (var voice in voices) if (voice != null && voice.isPlaying) { speaking = true; break; }
            music.volume = Mathf.MoveTowards(music.volume, speaking ? .025f : .11f, Time.unscaledDeltaTime * .3f);
        }

        void OnApplicationFocus(bool value) { focused = value; RefreshPlayback(); }
        void OnApplicationPause(bool value) { paused = value; RefreshPlayback(); }
        void OnEnable() => RefreshPlayback();
        void OnDisable() { if (music != null) music.Stop(); }
        void RefreshPlayback()
        {
            if (music == null) return;
            if (!focused || paused || !isActiveAndEnabled) { music.Pause(); return; }
            music.UnPause();
            if (!music.isPlaying) music.Play();
        }
    }
}
