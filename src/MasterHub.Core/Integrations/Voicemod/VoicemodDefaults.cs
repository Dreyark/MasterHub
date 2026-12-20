namespace MasterHub.Core.Integrations.Voicemod;

using System.Collections.Generic;
using MasterHub.Core.Localization;

public static class VoicemodDefaults
{
    public static IReadOnlyList<VoicemodVoiceItem> StandardVoices => new List<VoicemodVoiceItem>
    {
        new("nofx", ServiceText.Of("VoiceClean"), false),
        new("cave", ServiceText.Of("VoiceCave"), true),
        new("robot", "Robot", true),
        new("magic-chords", "Magic Chords (Autotune)", true),
        new("chipmunk", ServiceText.Of("VoiceChipmunk"), false),
        new("titan", ServiceText.Of("VoiceTitan"), false),
        new("demon", "Demon", false),
        new("astronaut", ServiceText.Of("VoiceAstronaut"), false),
        new("baby", ServiceText.Of("VoiceBaby"), false),
        new("cop", ServiceText.Of("VoicePolice"), false),
        new("walkie-talkie", "Walkie-Talkie", false),
        new("radio", "Radio FM", false),
        new("alien", ServiceText.Of("VoiceAlien"), false),
        new("transformer", "Transformer", false),
        new("crazy", ServiceText.Of("VoiceCrazy"), false),
        new("deep", ServiceText.Of("VoiceDeep"), false),
        new("helium", ServiceText.Of("VoiceHelium"), false),
        new("megaphone", ServiceText.Of("VoiceMegaphone"), false),
        new("spooky", ServiceText.Of("VoiceSpooky"), false),
        new("possession", ServiceText.Of("VoicePossession"), false),
        new("zombie", "Zombie", false),
        new("ogre", ServiceText.Of("VoiceOgre"), false),
        new("blocks", ServiceText.Of("VoiceBlocks"), false),
        new("custom", ServiceText.Of("VoiceCustom"), false)
    };

    public static IReadOnlyList<VoicemodSoundItem> StandardSounds => new List<VoicemodSoundItem>
    {
        new("vineboom", "Vine Boom", "once", true),
        new("airhorn", ServiceText.Of("SoundAirhorn"), "once", true),
        new("bruh", "Bruh", "once", true),
        new("applause", ServiceText.Of("SoundApplause"), "once", true),
        new("crickets", ServiceText.Of("SoundCrickets"), "once", true),
        new("sad_trombone", "Sad Trombone", "once", true),
        new("punch", ServiceText.Of("SoundPunch"), "once", true),
        new("dramatic_horn", "Dramatic Horn", "once", true),
        new("rimshot", "Ba-Dum-Tss (Rimshot)", "once", true),
        new("laugh", ServiceText.Of("SoundLaugh"), "once", true),
        new("cheering", ServiceText.Of("SoundCheering"), "once", true),
        new("quack", ServiceText.Of("SoundQuack"), "once", true),
        new("error", ServiceText.Of("SoundError"), "once", true),
        new("game_over", "Game Over", "once", true)
    };
}
