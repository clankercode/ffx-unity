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
    /// portraits). Menus used to stage their own figures and two differed from the field: Auron showed both right arms
    /// (the game hides one model) and wedding Yuna's back feathers hung straight down through her (the field keeps them
    /// in their authored shape). Every menu builds its figure here, so one change of rule reaches all of them:
    /// <list type="bullet">
    /// <item>bones: the model's <see cref="StateView3D.BoneDriver"/> and, for a swapped model, the retarget of the game
    /// model's motions onto it (<see cref="Animation.RetargetClipPose"/>);</item>
    /// <item>cloth and hair: <see cref="Build"/> and <see cref="OnRig"/>, moved after each pose by <see cref="AfterPose"/>;</item>
    /// <item>parts: <see cref="PartsMask"/>, the game's hidden models, applied as the field applies them
    /// (<see cref="HiddenParts.Apply"/>).</item>
    /// </list>
    /// The pose is the member's own idle loop (ReserveIdle): a menu has no game pose to read.
    /// </summary>
    internal sealed class MenuFigure
    {
        /// <summary>The field drops a pose gap this long or more (its cloth clock): the chains hold, they do not jump.</summary>
        internal const float MaxStepSeconds = 0.25f;

        internal readonly StateView3D.BoneDriver Bones;
        internal readonly Animation.RetargetClipPose? Retarget;
        internal readonly Animation.RigMap? ShownMap;
        /// <summary>Chains moved here after each pose by the field's rule; null when the figure has none.</summary>
        internal readonly Animation.ClothChainDriver? Chains;
        /// <summary>Bone chains hung straight down after each pose.</summary>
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
        /// the instance's <c>SkeletonNode_N</c> transforms by element.
        /// </summary>
        internal static MenuFigure Build(string gameModel, string model, ClassicLibrary.Instance instance, ClassicLibrary? library,
            IReadOnlyDictionary<int, Transform> allBones, bool swapped)
        {
            var bones = new StateView3D.BoneDriver(instance);
            Animation.RetargetClipPose? retarget = null;
            Animation.RigMap? shownMap = null;
            if (swapped && library != null)
                retarget = Animation.RetargetClipPose.TryCreate(gameModel, model, bones, library, out shownMap);
            return OnRig(gameModel, model, instance, bones, retarget, retarget?.Rig, shownMap, allBones,
                PartyPicker.PartyPickerStage.ClothOnlyChains(instance, allBones));
        }

        /// <summary>
        /// A menu figure on a driver that exists: the party chooser's (<see cref="Build"/>) or a battle holder's own, posed
        /// by <paramref name="retarget"/> (<paramref name="rig"/>) for its reserve portrait. <paramref name="extraHang"/> are
        /// chain bones hung as well as the rig map's (<see cref="Build"/> passes the model's cloth-only chains).
        /// </summary>
        internal static MenuFigure OnRig(string gameModel, string model, ClassicLibrary.Instance instance, StateView3D.BoneDriver bones,
            Animation.RetargetClipPose? retarget, Animation.RetargetRig? rig, Animation.RigMap? shownMap,
            IReadOnlyDictionary<int, Transform> allBones, Transform[][] extraHang)
        {
            var hang = PartyPicker.PartyPickerStage.MergeChains(extraHang, rig != null && shownMap != null
                ? Animation.RetargetClipPose.UnmappedRigChains(shownMap, allBones, bones, rig)
                : Array.Empty<Transform[]>());
            var body = hang.Length > 0
                ? PartyPicker.PartyPickerStage.ClearOfChains(PartyPicker.PartyPickerStage.BodyCapsules(instance), hang)
                : Array.Empty<PartyPicker.PartyPickerStage.BodyCapsule>();
            return new MenuFigure(bones, retarget, shownMap, null, hang, body,
                body.Length > 0 ? new PartyPicker.PartyPickerStage.PosedCapsule[body.Length] : Array.Empty<PartyPicker.PartyPickerStage.PosedCapsule>());
        }

        /// <summary>
        /// After the idle pose at <paramref name="seconds"/> of the figure's pose clock (game time): moves the chains by the
        /// time the pose moved, or holds them when it did not (a pause) or jumped (a cut: the loop wrapped, a re-stage).
        /// No allocation.
        /// </summary>
        internal void AfterPose(float seconds)
        {
            float dt = seconds - _posedAt;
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
        /// The parts of a menu figure to cut away, as the field cuts them: the game's hidden models of the character
        /// (<paramref name="live"/>: its own actor's while it is in the room; null: the game's rule for a menu character),
        /// Rikku's forearm (model 1) while her claw is on it (the game's <c>MsHideArm(6, 1)</c>), by the shown model's ids
        /// (<see cref="Looks.ModelDetail.ModelDetailSettings.RemapHiddenPartsMask"/>).
        /// </summary>
        internal static ulong PartsMask(ulong? live, string gameModel, string visualModel, bool clawOn)
        {
            ulong game = live ?? 0UL;
            if (clawOn && string.Equals(gameModel, "c007", StringComparison.OrdinalIgnoreCase)) game |= 1UL << 1;
            return Looks.ModelDetail.ModelDetailSettings.RemapHiddenPartsMask(gameModel, visualModel, game);
        }
    }
}
