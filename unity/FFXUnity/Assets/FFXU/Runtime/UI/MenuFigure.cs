// FFXU (lane B511, menu-model-fixes): the one path every menu takes to show a party member's model.
// Pure C# (MIT OR Apache-2.0).
#nullable enable
using System;
using System.Collections.Generic;
using FFXU.Runtime.Animation;
using UnityEngine;

namespace FFXU.Runtime.UI
{
    /// <summary>
    /// Lane B511: a party member's model shown where the field does not pose it (the party chooser, the battle's reserve
    /// portraits), by the field's rules, so no menu figure differs from the character in the room. Menus used to stage their
    /// own figures and two differed: Auron showed both right arms (the game hides one model) and wedding Yuna's back feathers
    /// hung straight down through her (the field keeps them in their authored shape). Every menu builds its figure here, so
    /// one change of rule reaches all of them:
    /// <list type="bullet">
    /// <item>bones: the model's <see cref="StateView3D.BoneDriver"/> and, for a swapped model, the retarget of the game
    /// model's motions onto it (<see cref="Animation.RetargetClipPose"/>);</item>
    /// <item>cloth and hair: a retargeted model gets the chain driver the field builds for it
    /// (<see cref="Animation.ClothChainDriver.CreateRetargeted"/>), a battle holder its own field driver; a model on its own
    /// skeleton is hung under gravity (<see cref="Build"/>): the field moves those chains with the game's cloth, which does
    /// not run for a menu figure;</item>
    /// <item>parts: <see cref="PartsMask"/>, the game's hidden models, applied as the field applies them
        /// (<see cref="HiddenParts.Apply"/>); the loading screen's party pool, where a member stands on its own skeleton, cuts
    /// the same ones (<see cref="StageParts"/>).</item>
    /// </list>
    /// The pose is the member's own idle loop (ReserveIdle): a menu has no game pose to read.
    /// </summary>
    internal sealed class MenuFigure
    {
        /// <summary>The field drops a pose gap this long or more (its cloth clock): the chains hold, they do not jump.</summary>
        internal const float MaxStepSeconds = 0.25f;

        /// <summary>The player's switch that shows every part of a model (settings flag <c>no-hidden-parts</c>).</summary>
        private static readonly bool NoHiddenParts = GameSettings.Flag("no-hidden-parts");

        internal readonly StateView3D.BoneDriver Bones;
        internal readonly Animation.RetargetClipPose? Retarget;
        internal readonly Animation.RigMap? ShownMap;
        /// <summary>Chains moved here after each pose by the field's rule; null when the figure has none.</summary>
        internal readonly Animation.ClothChainDriver? Chains;
        /// <summary>Bone chains hung straight down after each pose (a model on its own skeleton).</summary>
        internal readonly Transform[][] Hang;
        internal readonly PartyPicker.PartyPickerStage.BodyCapsule[] Body;
        internal readonly PartyPicker.PartyPickerStage.PosedCapsule[] BodyPosed;
        private bool _posed;
        private float _posedAt;

        private MenuFigure(StateView3D.BoneDriver bones, Animation.RetargetClipPose? retarget, Animation.RigMap? shownMap,
            Animation.ClothChainDriver? chains, Transform[][] hang, PartyPicker.PartyPickerStage.BodyCapsule[] body,
            PartyPicker.PartyPickerStage.PosedCapsule[] bodyPosed)
        {
            Bones = bones;
            Retarget = retarget;
            ShownMap = shownMap;
            Chains = chains;
            Hang = hang;
            Body = body;
            BodyPosed = bodyPosed;
        }

        /// <summary>
        /// A menu figure of <paramref name="model"/> standing in for game model <paramref name="gameModel"/>
        /// (<paramref name="swapped"/>: they differ): its bones, the retarget and its chains. <paramref name="allBones"/> are
        /// the instance's <c>SkeletonNode_N</c> transforms by element; <paramref name="bones"/> is a driver already made
        /// for the instance (the chooser indexes its bones with one), else one is made here.
        /// </summary>
        internal static MenuFigure Build(string gameModel, string model, ClassicLibrary.Instance instance, ClassicLibrary? library,
            IReadOnlyDictionary<int, Transform> allBones, bool swapped, StateView3D.BoneDriver? bones = null)
        {
            bones ??= new StateView3D.BoneDriver(instance);
            Animation.RetargetClipPose? retarget = null;
            Animation.RigMap? shownMap = null;
            if (swapped && library != null)
                retarget = Animation.RetargetClipPose.TryCreate(gameModel, model, bones, library, out shownMap);
            return OnRig(gameModel, model, instance, bones, retarget, retarget?.Rig, shownMap,
                PartyPicker.PartyPickerStage.ClothOnlyChains(instance, allBones), null);
        }

        /// <summary>
        /// A menu figure on a driver that exists: the party chooser's (<see cref="Build"/>) or a battle holder's own, posed
        /// by <paramref name="retarget"/> (<paramref name="rig"/>) for its reserve portrait. <paramref name="hang"/> are the
        /// chains to hang when the field has no rule for the figure; <paramref name="fieldChains"/> is the field's own driver
        /// of the holder: this figure steps it (<see cref="AfterPose"/>, review B511), the world never steps a reserve
        /// holder's (StateView3D.TickReplacementCloth passes a holder whose figure has chains over), so no chain moves
        /// twice a frame.
        /// </summary>
        internal static MenuFigure OnRig(string gameModel, string model, ClassicLibrary.Instance instance, StateView3D.BoneDriver bones,
            Animation.RetargetClipPose? retarget, Animation.RetargetRig? rig, Animation.RigMap? shownMap,
            Transform[][] hang, Animation.ClothChainDriver? fieldChains)
        {
            var chains = fieldChains;
            if (chains == null && rig != null && shownMap != null)
                chains = Animation.ClothChainDriver.CreateRetargeted(bones, gameModel, model, shownMap, rig, instance.Parts, new FigureRigView(bones, rig));
            if (chains != null) hang = Array.Empty<Transform[]>();
            var body = hang.Length > 0
                ? PartyPicker.PartyPickerStage.ClearOfChains(PartyPicker.PartyPickerStage.BodyCapsules(instance), hang)
                : Array.Empty<PartyPicker.PartyPickerStage.BodyCapsule>();
            return new MenuFigure(bones, retarget, shownMap, chains, hang, body,
                body.Length > 0 ? new PartyPicker.PartyPickerStage.PosedCapsule[body.Length] : Array.Empty<PartyPicker.PartyPickerStage.PosedCapsule>());
        }

        /// <summary>
        /// After the idle pose at <paramref name="seconds"/> of the figure's pose clock (game time): moves the chains by the
        /// time the pose moved, or holds them when it did not (a pause) or jumped (a cut: a re-stage, another pose). A clock
        /// taken modulo its loop (<paramref name="loopSeconds"/>, review B511) wrapped when it went back: that is one
        /// ordinary step across the seam, not a cut, so the chains do not snap back at every turn of the loop.
        /// No allocation.
        /// </summary>
        internal void AfterPose(float seconds, float loopSeconds = 0f)
        {
            float dt = seconds - _posedAt;
            if (_posed && dt < 0f && loopSeconds > 0f) dt += loopSeconds;
            bool cut = !_posed || !(dt > 0f && dt < MaxStepSeconds);
            _posed = true;
            _posedAt = seconds;
            if (Chains != null) Chains.Tick(null, 0, cut ? 0f : dt, 1f, cut, null, null);
            else if (Hang.Length > 0)
            {
                PartyPicker.PartyPickerStage.PoseBody(Body, BodyPosed);
                PartyPicker.PartyPickerStage.HangChains(Hang, BodyPosed);
            }
        }

        /// <summary>
        /// Review B511, the census's one comparison: whether a menu figure cuts what the field cuts for the same character.
        /// <paramref name="game"/>: the game's hidden models of the character as the field has them (null: the character
        /// is not in the room, so the game's rule for a menu character), <paramref name="clawOn"/>: the figure holds
        /// Rikku's claw (its forearm is a menu's own cut, the game's <c>MsHideArm(6, 1)</c>, left out), <paramref
        /// name="battlePose"/>: the pose set the figure plays (lane B542, <see cref="PoseOf"/>: its pose-set parts are that
        /// set's, which the field may not show now). <paramref name="figureApplied"/> must be the parts rule's answer
        /// (<see cref="PartsMask(ulong?, string, string, bool, bool?)"/>). Where the field shows the model the figure shows
        /// (<paramref name="sameModel"/>), the submeshes say it too: a model the field cuts away (<paramref
        /// name="fieldCut"/>) is cut on the figure (<paramref name="figureCut"/>), and a model of that model (<paramref
        /// name="present"/>) the figure cuts is cut in the field, apart from the pose-set parts, which must be cut on the
        /// figure exactly as its rule says. Pure: for the tests.
        /// </summary>
        internal static bool PartsAgree(ulong? game, string gameModel, string model, bool clawOn, ulong figureApplied,
            ulong figureCut, bool sameModel, ulong fieldCut, ulong present, bool? battlePose = null)
        {
            if (figureApplied != PartsMask(game, gameModel, model, clawOn, battlePose)) return false;
            if (!sameModel) return true;
            ulong claw = clawOn && string.Equals(gameModel, "c007", StringComparison.OrdinalIgnoreCase) ? 1UL << 1 : 0UL;
            // the pose-set parts by their ids on the game model itself (an outfit's ids differ, and its rule cuts all or none)
            ulong pose = battlePose != null && string.Equals(gameModel, model, StringComparison.OrdinalIgnoreCase)
                ? HiddenParts.PoseParts(gameModel) : 0UL;
            if (((figureCut ^ figureApplied) & pose & present) != 0UL) return false;
            return (fieldCut & ~pose & ~figureCut) == 0UL && (figureCut & ~claw & ~pose & present & ~fieldCut) == 0UL;
        }

        /// <summary>
        /// The parts of a menu figure to cut away, as the game shows the character: its hidden models
        /// (<paramref name="live"/>: its own actor's while it is in the room; null: the game's rule for a menu character,
        /// <see cref="HiddenParts.MenuDefault"/>), with the parts that go with a pose set as the game has them on the pose
        /// the figure plays (lane B542, <paramref name="battlePose"/> from <see cref="PoseOf"/>, <see cref="HiddenParts.ForPose"/>:
        /// on a battle idle Auron's free arm in the sleeve, not the one tucked in his coat; null keeps the game's), Rikku's
        /// forearm (model 1) while her claw is on it (the game's <c>MsHideArm(6, 1)</c>), by the shown model's ids
        /// (<see cref="Looks.ModelDetail.ModelDetailSettings.RemapHiddenPartsMask"/>). No allocation.
        /// </summary>
        internal static ulong PartsMask(ulong? live, string gameModel, string visualModel, bool clawOn, bool? battlePose = null)
        {
            ulong game = HiddenParts.ForPose(live ?? HiddenParts.MenuDefault(gameModel), gameModel, battlePose);
            if (clawOn && string.Equals(gameModel, "c007", StringComparison.OrdinalIgnoreCase)) game |= 1UL << 1;
            return Looks.ModelDetail.ModelDetailSettings.RemapHiddenPartsMask(gameModel, visualModel, game);
        }

        /// <summary>
        /// Lane B542: the pose set of a figure posed by <paramref name="clip"/>: true for a battle idle
        /// (<see cref="ReserveIdle.Clip.Kind"/> 0), false for the field idle the actor stood in (kind 1), null with no clip
        /// (the rest pose: no set, the game's parts stay).
        /// </summary>
        internal static bool? PoseOf(ReserveIdle.Clip? clip) => clip == null ? (bool?)null : clip.Kind == 0;

        /// <summary>
        /// <see cref="PartsMask(ulong?, string, string, bool, bool?)"/> for the character as the game has it now: its own
        /// actor's parts while it is in the room (<see cref="StateView3D.LiveHiddenMask"/>), else the game's rule, on the
        /// pose set the figure plays; nothing of the game's cut while the player turned hidden parts off.
        /// </summary>
        internal static ulong PartsMask(string gameModel, string visualModel, bool clawOn, bool? battlePose = null) =>
            NoHiddenParts ? PartsMask(0UL, gameModel, visualModel, clawOn)
                : PartsMask(StateView3D.Instance?.LiveHiddenMask(gameModel), gameModel, visualModel, clawOn, battlePose);

        /// <summary>
        /// A party member staged whole on its own skeleton (the loading screen's party pool) gets the cuts every menu
        /// figure gets (<see cref="PartsMask(string, string, bool, bool?)"/> on the pose it plays, <paramref
        /// name="battlePose"/>; a staged model holds no weapon, so no claw). Returns the mask, to hand to
        /// <see cref="RestoreParts"/>.
        /// </summary>
        internal static ulong StageParts(HiddenParts hidden, ClassicLibrary.Instance instance, string gameModel,
            string visualModel, bool? battlePose = null)
        {
            ulong mask = PartsMask(gameModel, visualModel, false, battlePose);
            if (mask != 0UL) hidden.Apply(instance, mask, ~mask);
            return mask;
        }

        /// <summary>
        /// Shows again what <see cref="StageParts"/> cut (<paramref name="mask"/>: what it applied, the bits
        /// <see cref="HiddenParts.Apply"/> knows it set): the staged model goes back to its pool whole.
        /// </summary>
        internal static void RestoreParts(HiddenParts hidden, ClassicLibrary.Instance instance, ulong mask)
        {
            if (mask != 0UL) hidden.Apply(instance, 0UL, mask);
        }
    }

    /// <summary>
    /// Lane B511: the <see cref="IRigView"/> of a menu figure: its canonical bones by name, for the chain driver's body
    /// collision (what the field's mapped view answers for a character in the room). Nothing else is asked of one: a menu
    /// figure has no game pose, sockets or ragdoll.
    /// </summary>
    internal sealed class FigureRigView : ClassicRigView, IRigView
    {
        private readonly StateView3D.BoneDriver _driver;
        private readonly RetargetRig _rig;

        internal FigureRigView(StateView3D.BoneDriver driver, RetargetRig rig) : base(driver.InstanceRoot!.gameObject)
        {
            _driver = driver;
            _rig = rig;
        }

        Transform? IRigView.Bone(string name) =>
            _rig.ByName.TryGetValue(name, out int idx) && idx >= 0 && idx < _driver.BoneCount ? _driver.BoneTransform(idx) : null;
    }
}
