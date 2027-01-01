using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;

namespace Backrooms.Editor
{
    /// <summary>
    /// Phase-5f: Builds Unity Humanoid Avatars straight onto the converted Blender Rigify NBC Hazmat
    /// glTFast rigs (LOD0 + LOD1) using the exact 62 bone names from hazmat_report.json, and wires all
    /// 53 selected Mobility Pro In-Place + AimOffset FBX animations (CopyFromOther SK_Mannequin Avatar)
    /// into a single zero-bloat AnimatorController (~2-4 MB compressed curves in APK, ZERO mannequin meshes!).
    /// </summary>
    public static class HazmatAnimatorBuilder
    {
        public const string MobilityRoot = "Assets/Art/Animations/MobilityPro";
        public const string MasterAvatarFbx = MobilityRoot + "/SK_Mannequin.fbx";
        public const string InPlaceDir = MobilityRoot + "/InPlace";
        public const string AimOffsetDir = MobilityRoot + "/AimOffset";
        public const string OutDir = "Assets/Generated/A24/Player";
        public const string ControllerPath = OutDir + "/HazmatLocomotion.controller";
        public const string HeadMaskPath = OutDir + "/HazmatHeadMask.mask";

        private static readonly (string human, string rigify)[] CoreBoneMap =
        {
            ("Hips", "spine"),
            ("Spine", "spine.001"),
            ("Chest", "spine.002"),
            ("Neck", "spine.004"),
            ("Head", "spine.005"),
            ("LeftShoulder", "shoulder.L"),
            ("LeftUpperArm", "upper_arm.L"),
            ("LeftLowerArm", "forearm.L"),
            ("LeftHand", "hand.L"),
            ("RightShoulder", "shoulder.R"),
            ("RightUpperArm", "upper_arm.R"),
            ("RightLowerArm", "forearm.R"),
            ("RightHand", "hand.R"),
            ("LeftUpperLeg", "thigh.L"),
            ("LeftLowerLeg", "shin.L"),
            ("LeftFoot", "foot.L"),
            ("RightUpperLeg", "thigh.R"),
            ("RightLowerLeg", "shin.R"),
            ("RightFoot", "foot.R")
        };

        private static readonly (string human, string rigify)[] OptionalBoneMap =
        {
            ("UpperChest", "spine.003"),
            ("LeftToes", "toe.L"),
            ("RightToes", "toe.R"),
            ("Left Thumb Proximal", "thumb.01.L"),
            ("Left Thumb Intermediate", "thumb.02.L"),
            ("Left Thumb Distal", "thumb.03.L"),
            ("Left Index Proximal", "f_index.01.L"),
            ("Left Index Intermediate", "f_index.02.L"),
            ("Left Index Distal", "f_index.03.L"),
            ("Left Middle Proximal", "f_middle.01.L"),
            ("Left Middle Intermediate", "f_middle.02.L"),
            ("Left Middle Distal", "f_middle.03.L"),
            ("Left Ring Proximal", "f_ring.01.L"),
            ("Left Ring Intermediate", "f_ring.02.L"),
            ("Left Ring Distal", "f_ring.03.L"),
            ("Left Little Proximal", "f_pinky.01.L"),
            ("Left Little Intermediate", "f_pinky.02.L"),
            ("Left Little Distal", "f_pinky.03.L"),
            ("Right Thumb Proximal", "thumb.01.R"),
            ("Right Thumb Intermediate", "thumb.02.R"),
            ("Right Thumb Distal", "thumb.03.R"),
            ("Right Index Proximal", "f_index.01.R"),
            ("Right Index Intermediate", "f_index.02.R"),
            ("Right Index Distal", "f_index.03.R"),
            ("Right Middle Proximal", "f_middle.01.R"),
            ("Right Middle Intermediate", "f_middle.02.R"),
            ("Right Middle Distal", "f_middle.03.R"),
            ("Right Ring Proximal", "f_ring.01.R"),
            ("Right Ring Intermediate", "f_ring.02.R"),
            ("Right Ring Distal", "f_ring.03.R"),
            ("Right Little Proximal", "f_pinky.01.R"),
            ("Right Little Intermediate", "f_pinky.02.R"),
            ("Right Little Distal", "f_pinky.03.R")
        };

        private static readonly string[] LoopingInPlace =
        {
            "MOB1_M1_Stand_Relaxed_Idle_IP",
            "MOB1_M1_Stand_Relaxed_Idle_v2_IP",
            "MOB1_M1_Walk_F_IP",
            "MOB1_M1_Walk_B_IP",
            "MOB1_M1_Walk_L_IP",
            "MOB1_M1_Walk_R_IP",
            "MOB1_M1_Walk_FL_Loop_IP",
            "MOB1_M1_Walk_FR_Loop_IP",
            "MOB1_M1_Walk_BL_BkPd_Loop_IP",
            "MOB1_M1_Walk_BR_BkPd_Loop_IP",
            "MOB1_M1_Jog_F_IP",
            "MOB1_M1_Jog_B_IP",
            "MOB1_M1_Jog_L_IP",
            "MOB1_M1_Jog_R_IP",
            "MOB1_M1_Jog_FL_Loop_IP",
            "MOB1_M1_Jog_FR_Loop_IP",
            "MOB1_M1_Jog_BL_BkPd_Loop_IP",
            "MOB1_M1_Jog_BR_BkPd_Loop_IP",
            "MOB1_M1_Run_F_IP",
            "MOB1_M1_Run_L_IP",
            "MOB1_M1_Run_R_IP",
            "MOB1_M1_Run_FL_Loop_IP",
            "MOB1_M1_Run_FR_Loop_IP",
            "MOB1_M1_Crouch_Idle_IP",
            "MOB1_M1_Crouch_Idle_V2_IP",
            "MOB1_M1_CrouchWalk_F_IP",
            "MOB1_M1_CrouchWalk_B_IP",
            "MOB1_M1_CrouchWalk_L_IP",
            "MOB1_M1_CrouchWalk_R_IP",
            "MOB1_M1_CrouchWalk_FL_Loop_IP",
            "MOB1_M1_CrouchWalk_FR_Loop_IP",
            "MOB1_M1_CrouchWalk_BL_BkPd_Loop_IP",
            "MOB1_M1_CrouchWalk_BR_BkPd_Loop_IP"
        };

        private static readonly string[] OneShotInPlace =
        {
            "MOB1_M1_Stand_Relaxed_to_Crouch_IP",
            "MOB1_M1_Crouch_to_Stand_Relaxed_IP",
            "MOB1_M1_Stand_Relaxed_L90_IP",
            "MOB1_M1_Stand_Relaxed_R_90_IP",
            "MOB1_M1_Crouch_L_90_IP",
            "MOB1_M1_Crouch_R_90_IP",
            "MOB1_M1_Stand_Relaxed_Death_F_IP",
            "MOB1_M1_Stand_Relaxed_Death_B_IP",
            "MOB1_M1_Stand_Relaxed_Death_L_IP",
            "MOB1_M1_Stand_Relaxed_Death_R_IP"
        };

        private static readonly string[] AimOffsetClips =
        {
            "MOB1_M1_Stand_Relaxed_Look_Center",
            "MOB1_M1_Stand_Relaxed_Look_U90",
            "MOB1_M1_Stand_Relaxed_Look_D90",
            "MOB1_M1_Stand_Relaxed_Look_L90",
            "MOB1_M1_Stand_Relaxed_Look_R90",
            "MOB1_M1_Crouch_Look_Center",
            "MOB1_M1_Crouch_Look_U90",
            "MOB1_M1_Crouch_Look_D90",
            "MOB1_M1_Crouch_Look_L90",
            "MOB1_M1_Crouch_Look_R90"
        };

        public static Avatar BuildHumanoidAvatarForInstance(GameObject rigRoot, string assetSavePath, out int mappedCount)
        {
            mappedCount = 0;
            if (rigRoot == null) return null;
            Directory.CreateDirectory(OutDir);

            // CRITICAL PHASE-6 FIX: Force Blender Rigify A-pose (~45 deg arms down) into a mathematically pure
            // Unity horizontal T-pose (+-X arms, -Y legs) BEFORE building HumanDescription so Mobility Pro's
            // T-pose SK_Mannequin clips stop pulling arms into the ribs ("banana shrug")!
            Transform[] allTf = rigRoot.GetComponentsInChildren<Transform>(true);
            Quaternion[] savedLocalRots = new Quaternion[allTf.Length];
            for (int i = 0; i < allTf.Length; i++) savedLocalRots[i] = allTf[i].localRotation;

            ForceHumanTPose(rigRoot, allTf);

            HashSet<string> usedNames = new HashSet<string>(StringComparer.Ordinal);
            List<SkeletonBone> skelList = new List<SkeletonBone>(allTf.Length);
            Dictionary<string, Transform> tfByName = new Dictionary<string, Transform>(allTf.Length, StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < allTf.Length; i++)
            {
                Transform t = allTf[i];
                if (!usedNames.Add(t.name)) continue;
                bool isRoot = (t == rigRoot.transform);
                skelList.Add(new SkeletonBone
                {
                    name = t.name,
                    position = isRoot ? Vector3.zero : t.localPosition,
                    rotation = isRoot ? Quaternion.identity : t.localRotation,
                    scale = isRoot ? Vector3.one : t.localScale
                });
                if (!tfByName.ContainsKey(t.name))
                    tfByName[t.name] = t;
            }

            // First try full 52-bone Humanoid mapping (incl. UpperChest + Toes + 30 fingers); fall back to core 19 if needed.
            Avatar av = TryBuildAvatar(rigRoot, skelList.ToArray(), tfByName, true, out mappedCount);
            if (av == null || !av.isValid || !av.isHuman)
            {
                Debug.LogWarning("[Phase-6][Hazmat] Full 52-bone Humanoid Avatar invalid; retrying core 19 bones...");
                if (av != null) UnityEngine.Object.DestroyImmediate(av);
                av = TryBuildAvatar(rigRoot, skelList.ToArray(), tfByName, false, out mappedCount);
            }

            // Restore original local rotations on the prefab instance (Avatar stores the clean T-pose reference permanently!)
            for (int i = 0; i < allTf.Length; i++) allTf[i].localRotation = savedLocalRots[i];

            if (av == null || !av.isValid || !av.isHuman)
            {
                Debug.LogWarning($"[Phase-6][Hazmat] Could not build valid Humanoid Avatar for '{rigRoot.name}' (valid={av != null && av.isValid}, human={av != null && av.isHuman}).");
                if (av != null) UnityEngine.Object.DestroyImmediate(av);
                return null;
            }

            av.name = Path.GetFileNameWithoutExtension(assetSavePath);
            Avatar existing = AssetDatabase.LoadAssetAtPath<Avatar>(assetSavePath);
            if (existing != null) AssetDatabase.DeleteAsset(assetSavePath);
            AssetDatabase.CreateAsset(av, assetSavePath);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Phase-6][Hazmat] Built T-posed Humanoid Avatar '{assetSavePath}' | valid={av.isValid} human={av.isHuman} mapped={mappedCount}");
            return AssetDatabase.LoadAssetAtPath<Avatar>(assetSavePath);
        }

        private static void ForceHumanTPose(GameObject rigRoot, Transform[] allTf)
        {
            Transform Find(string n)
            {
                for (int i = 0; i < allTf.Length; i++)
                    if (string.Equals(allTf[i].name, n, StringComparison.OrdinalIgnoreCase)) return allTf[i];
                return null;
            }

            Transform uaL = Find("upper_arm.L"), faL = Find("forearm.L"), hL = Find("hand.L");
            Transform uaR = Find("upper_arm.R"), faR = Find("forearm.R"), hR = Find("hand.R");
            Transform thL = Find("thigh.L"), shL = Find("shin.L"), ftL = Find("foot.L");
            Transform thR = Find("thigh.R"), shR = Find("shin.R"), ftR = Find("foot.R");
            if (uaL == null || uaR == null) return;

            // Measure TRUE horizontal left/right axis directly from upper_arm positions (zero handedness guesswork!)
            Vector3 lr = uaR.position - uaL.position;
            lr.y = 0f;
            if (lr.sqrMagnitude < 0.0001f) lr = rigRoot.transform.right;
            Vector3 toRight = lr.normalized;
            Vector3 toLeft = -toRight;

            Vector3 preArmL = faL != null ? (faL.position - uaL.position).normalized : Vector3.zero;
            Vector3 preArmR = faR != null ? (faR.position - uaR.position).normalized : Vector3.zero;

            // Straighten arms horizontally outward (true T-pose!) and legs straight downward (-Y)
            AlignBoneToward(uaL, faL, toLeft);
            AlignBoneToward(faL, hL, toLeft);
            AlignBoneToward(uaR, faR, toRight);
            AlignBoneToward(faR, hR, toRight);
            AlignBoneToward(thL, shL, Vector3.down);
            AlignBoneToward(shL, ftL, Vector3.down);
            AlignBoneToward(thR, shR, Vector3.down);
            AlignBoneToward(shR, ftR, Vector3.down);

            Vector3 postArmL = faL != null ? (faL.position - uaL.position).normalized : Vector3.zero;
            Vector3 postArmR = faR != null ? (faR.position - uaR.position).normalized : Vector3.zero;
            Debug.Log($"[Phase-6][TPose] '{rigRoot.name}' preL={preArmL} postL={postArmL} | preR={preArmR} postR={postArmR}");
        }

        private static void AlignBoneToward(Transform bone, Transform child, Vector3 worldTargetDir)
        {
            if (bone == null || child == null) return;
            Vector3 curDir = child.position - bone.position;
            if (curDir.sqrMagnitude < 0.00001f) return;
            Quaternion delta = Quaternion.FromToRotation(curDir.normalized, worldTargetDir.normalized);
            bone.rotation = delta * bone.rotation;
        }

        private static Avatar TryBuildAvatar(GameObject rigRoot, SkeletonBone[] skel, Dictionary<string, Transform> tfByName, bool includeOptional, out int mappedCount)
        {
            List<HumanBone> hb = new List<HumanBone>(52);
            AddMappedBones(hb, CoreBoneMap, tfByName);
            if (includeOptional) AddMappedBones(hb, OptionalBoneMap, tfByName);
            mappedCount = hb.Count;

            HumanDescription hd = new HumanDescription
            {
                human = hb.ToArray(),
                skeleton = skel,
                upperArmTwist = 0.5f,
                lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f,
                lowerLegTwist = 0.5f,
                armStretch = 0.05f,
                legStretch = 0.05f,
                feetSpacing = 0f,
                hasTranslationDoF = false
            };
            return AvatarBuilder.BuildHumanAvatar(rigRoot, hd);
        }

        private static void AddMappedBones(List<HumanBone> dst, (string human, string rigify)[] pairs, Dictionary<string, Transform> tfByName)
        {
            for (int i = 0; i < pairs.Length; i++)
            {
                if (!tfByName.TryGetValue(pairs[i].rigify, out Transform t)) continue;
                HumanBone bone = new HumanBone
                {
                    humanName = pairs[i].human,
                    boneName = t.name
                };
                bone.limit.useDefaultValues = true;
                dst.Add(bone);
            }
        }

        public static RuntimeAnimatorController BuildLocomotionController(out int loadedClipCount)
        {
            loadedClipCount = 0;
            if (!File.Exists(MasterAvatarFbx))
            {
                Debug.LogWarning($"[Phase-5f][MoCap] '{MasterAvatarFbx}' not found; keeping procedural bone sway fallback.");
                return null;
            }

            Directory.CreateDirectory(OutDir);

            // 1) Guarantee master UE4 Mannequin T-pose Humanoid Avatar is ready
            ModelImporter masterImp = AssetImporter.GetAtPath(MasterAvatarFbx) as ModelImporter;
            if (masterImp != null && (masterImp.animationType != ModelImporterAnimationType.Human || masterImp.avatarSetup != ModelImporterAvatarSetup.CreateFromThisModel))
            {
                masterImp.animationType = ModelImporterAnimationType.Human;
                masterImp.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
                masterImp.importAnimation = false;
                masterImp.materialImportMode = ModelImporterMaterialImportMode.None;
                masterImp.importCameras = false;
                masterImp.importLights = false;
                masterImp.isReadable = false;
                masterImp.SaveAndReimport();
            }

            Avatar masterAvatar = LoadAvatarSubAsset(MasterAvatarFbx);
            if (masterAvatar == null || !masterAvatar.isValid || !masterAvatar.isHuman)
            {
                AssetDatabase.ImportAsset(MasterAvatarFbx, ImportAssetOptions.ForceUpdate);
                masterAvatar = LoadAvatarSubAsset(MasterAvatarFbx);
            }
            if (masterAvatar == null || !masterAvatar.isValid || !masterAvatar.isHuman)
            {
                Debug.LogError("[Phase-5f][MoCap] Master SK_Mannequin.fbx Humanoid Avatar failed validation!");
                return null;
            }

            // 2) Configure CopyFromOther Avatar + bake-in-place root locks across all 53 selected clips
            Dictionary<string, AnimationClip> clips = new Dictionary<string, AnimationClip>(64, StringComparer.Ordinal);
            for (int i = 0; i < LoopingInPlace.Length; i++)
            {
                AnimationClip c = ImportAndLoadClip($"{InPlaceDir}/{LoopingInPlace[i]}.fbx", masterAvatar, true);
                if (c != null) { clips[LoopingInPlace[i]] = c; loadedClipCount++; }
            }
            for (int i = 0; i < OneShotInPlace.Length; i++)
            {
                AnimationClip c = ImportAndLoadClip($"{InPlaceDir}/{OneShotInPlace[i]}.fbx", masterAvatar, false);
                if (c != null) { clips[OneShotInPlace[i]] = c; loadedClipCount++; }
            }
            for (int i = 0; i < AimOffsetClips.Length; i++)
            {
                AnimationClip c = ImportAndLoadClip($"{AimOffsetDir}/{AimOffsetClips[i]}.fbx", masterAvatar, true);
                if (c != null) { clips[AimOffsetClips[i]] = c; loadedClipCount++; }
            }

            if (!clips.ContainsKey("MOB1_M1_Stand_Relaxed_Idle_IP") || !clips.ContainsKey("MOB1_M1_Walk_F_IP"))
            {
                Debug.LogError($"[Phase-5f][MoCap] Core clips missing (loaded={loadedClipCount}); aborting controller creation.");
                return null;
            }

            // 3) Build AnimatorController cleanly (Base Layer + Head-only AimOffset Override Layer)
            if (AssetDatabase.LoadAssetAtPath<AnimatorController>(ControllerPath) != null)
                AssetDatabase.DeleteAsset(ControllerPath);

            AnimatorController ctrl = AnimatorController.CreateAnimatorControllerAtPath(ControllerPath);
            ctrl.AddParameter("VelX", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("VelZ", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("Crouching", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("TurnRate", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("LookYaw", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("LookPitch", AnimatorControllerParameterType.Float);
            ctrl.AddParameter("IsDead", AnimatorControllerParameterType.Bool);
            ctrl.AddParameter("DeathVariant", AnimatorControllerParameterType.Int);
            ctrl.AddParameter("IdleAlt", AnimatorControllerParameterType.Float);

            AnimatorStateMachine sm = ctrl.layers[0].stateMachine;

            // Standing 2D Freeform Directional BlendTree (22 clips: Idle + 8 Walk + 8 Jog + 5 Run!)
            BlendTree standTree = NewSubBlendTree(ctrl, "StandingLocoBT", BlendTreeType.FreeformDirectional2D, "VelX", "VelZ");
            AddChild(standTree, clips, "MOB1_M1_Stand_Relaxed_Idle_IP", 0f, 0f);
            AddRing8(standTree, clips, 2.8f,
                "MOB1_M1_Walk_F_IP", "MOB1_M1_Walk_B_IP", "MOB1_M1_Walk_L_IP", "MOB1_M1_Walk_R_IP",
                "MOB1_M1_Walk_FL_Loop_IP", "MOB1_M1_Walk_FR_Loop_IP", "MOB1_M1_Walk_BL_BkPd_Loop_IP", "MOB1_M1_Walk_BR_BkPd_Loop_IP");
            AddRing8(standTree, clips, 3.9f,
                "MOB1_M1_Jog_F_IP", "MOB1_M1_Jog_B_IP", "MOB1_M1_Jog_L_IP", "MOB1_M1_Jog_R_IP",
                "MOB1_M1_Jog_FL_Loop_IP", "MOB1_M1_Jog_FR_Loop_IP", "MOB1_M1_Jog_BL_BkPd_Loop_IP", "MOB1_M1_Jog_BR_BkPd_Loop_IP");
            AddChild(standTree, clips, "MOB1_M1_Run_F_IP", 0f, 4.8f);
            AddChild(standTree, clips, "MOB1_M1_Run_L_IP", -4.8f, 0f);
            AddChild(standTree, clips, "MOB1_M1_Run_R_IP", 4.8f, 0f);
            AddChild(standTree, clips, "MOB1_M1_Run_FL_Loop_IP", -3.39f, 3.39f);
            AddChild(standTree, clips, "MOB1_M1_Run_FR_Loop_IP", 3.39f, 3.39f);

            AnimatorState stStand = sm.AddState("Standing", new Vector3(260, 40));
            stStand.motion = standTree;
            sm.defaultState = stStand;

            AnimatorState stStandIdleV2 = sm.AddState("StandIdleV2", new Vector3(260, -70));
            stStandIdleV2.motion = GetClipOrNull(clips, "MOB1_M1_Stand_Relaxed_Idle_v2_IP");
            if (stStandIdleV2.motion != null)
            {
                var tIn = stStand.AddTransition(stStandIdleV2);
                tIn.hasExitTime = false; tIn.duration = 0.25f;
                tIn.AddCondition(AnimatorConditionMode.Less, 0.12f, "Speed");
                tIn.AddCondition(AnimatorConditionMode.Greater, 0.5f, "IdleAlt");
                var tOut = stStandIdleV2.AddTransition(stStand);
                tOut.hasExitTime = false; tOut.duration = 0.20f;
                tOut.AddCondition(AnimatorConditionMode.Less, 0.5f, "IdleAlt");
                var tMove = stStandIdleV2.AddTransition(stStand);
                tMove.hasExitTime = false; tMove.duration = 0.12f;
                tMove.AddCondition(AnimatorConditionMode.Greater, 0.18f, "Speed");
                var tCr = stStandIdleV2.AddTransition(stStand);
                tCr.hasExitTime = false; tCr.duration = 0.10f;
                tCr.AddCondition(AnimatorConditionMode.If, 0f, "Crouching");
            }

            // Crouching 2D Freeform Directional BlendTree (9 clips: Idle + 8 CrouchWalk!)
            BlendTree crouchTree = NewSubBlendTree(ctrl, "CrouchLocoBT", BlendTreeType.FreeformDirectional2D, "VelX", "VelZ");
            AddChild(crouchTree, clips, "MOB1_M1_Crouch_Idle_IP", 0f, 0f);
            AddRing8(crouchTree, clips, 1.75f,
                "MOB1_M1_CrouchWalk_F_IP", "MOB1_M1_CrouchWalk_B_IP", "MOB1_M1_CrouchWalk_L_IP", "MOB1_M1_CrouchWalk_R_IP",
                "MOB1_M1_CrouchWalk_FL_Loop_IP", "MOB1_M1_CrouchWalk_FR_Loop_IP", "MOB1_M1_CrouchWalk_BL_BkPd_Loop_IP", "MOB1_M1_CrouchWalk_BR_BkPd_Loop_IP");

            AnimatorState stCrouch = sm.AddState("Crouching", new Vector3(260, 220));
            stCrouch.motion = crouchTree;

            AnimatorState stCrouchIdleV2 = sm.AddState("CrouchIdleV2", new Vector3(260, 330));
            stCrouchIdleV2.motion = GetClipOrNull(clips, "MOB1_M1_Crouch_Idle_V2_IP");
            if (stCrouchIdleV2.motion != null)
            {
                var tIn = stCrouch.AddTransition(stCrouchIdleV2);
                tIn.hasExitTime = false; tIn.duration = 0.25f;
                tIn.AddCondition(AnimatorConditionMode.Less, 0.10f, "Speed");
                tIn.AddCondition(AnimatorConditionMode.Greater, 0.5f, "IdleAlt");
                var tOut = stCrouchIdleV2.AddTransition(stCrouch);
                tOut.hasExitTime = false; tOut.duration = 0.20f;
                tOut.AddCondition(AnimatorConditionMode.Less, 0.5f, "IdleAlt");
                var tMove = stCrouchIdleV2.AddTransition(stCrouch);
                tMove.hasExitTime = false; tMove.duration = 0.12f;
                tMove.AddCondition(AnimatorConditionMode.Greater, 0.16f, "Speed");
                var tUn = stCrouchIdleV2.AddTransition(stCrouch);
                tUn.hasExitTime = false; tUn.duration = 0.10f;
                tUn.AddCondition(AnimatorConditionMode.IfNot, 0f, "Crouching");
            }

            // Stand <-> Crouch transitions (uses real mocap Stand_to_Crouch / Crouch_to_Stand!)
            AnimatorState stToCrouch = sm.AddState("StandToCrouch", new Vector3(480, 120));
            stToCrouch.motion = GetClipOrNull(clips, "MOB1_M1_Stand_Relaxed_to_Crouch_IP");
            AnimatorState stToStand = sm.AddState("CrouchToStand", new Vector3(60, 120));
            stToStand.motion = GetClipOrNull(clips, "MOB1_M1_Crouch_to_Stand_Relaxed_IP");

            if (stToCrouch.motion != null)
            {
                var t1 = stStand.AddTransition(stToCrouch);
                t1.hasExitTime = false; t1.duration = 0.12f;
                t1.AddCondition(AnimatorConditionMode.If, 0f, "Crouching");
                var t2 = stToCrouch.AddTransition(stCrouch);
                t2.hasExitTime = true; t2.exitTime = 0.72f; t2.duration = 0.18f;
                var tAbort = stToCrouch.AddTransition(stCrouch);
                tAbort.hasExitTime = false; tAbort.duration = 0.12f;
                tAbort.AddCondition(AnimatorConditionMode.Greater, 0.35f, "Speed");
            }
            else
            {
                var tDirect = stStand.AddTransition(stCrouch);
                tDirect.hasExitTime = false; tDirect.duration = 0.18f;
                tDirect.AddCondition(AnimatorConditionMode.If, 0f, "Crouching");
            }

            if (stToStand.motion != null)
            {
                var t1 = stCrouch.AddTransition(stToStand);
                t1.hasExitTime = false; t1.duration = 0.12f;
                t1.AddCondition(AnimatorConditionMode.IfNot, 0f, "Crouching");
                var t2 = stToStand.AddTransition(stStand);
                t2.hasExitTime = true; t2.exitTime = 0.72f; t2.duration = 0.18f;
                var tAbort = stToStand.AddTransition(stStand);
                tAbort.hasExitTime = false; tAbort.duration = 0.12f;
                tAbort.AddCondition(AnimatorConditionMode.Greater, 0.35f, "Speed");
            }
            else
            {
                var tDirect = stCrouch.AddTransition(stStand);
                tDirect.hasExitTime = false; tDirect.duration = 0.18f;
                tDirect.AddCondition(AnimatorConditionMode.IfNot, 0f, "Crouching");
            }

            // Turn-in-place states (Stand L90 / R90 & Crouch L90 / R90)
            WireTurnState(sm, stStand, "StandTurnL", GetClipOrNull(clips, "MOB1_M1_Stand_Relaxed_L90_IP"), false, -0.45f, new Vector3(540, -20));
            WireTurnState(sm, stStand, "StandTurnR", GetClipOrNull(clips, "MOB1_M1_Stand_Relaxed_R_90_IP"), false, 0.45f, new Vector3(540, 40));
            WireTurnState(sm, stCrouch, "CrouchTurnL", GetClipOrNull(clips, "MOB1_M1_Crouch_L_90_IP"), true, -0.45f, new Vector3(540, 220));
            WireTurnState(sm, stCrouch, "CrouchTurnR", GetClipOrNull(clips, "MOB1_M1_Crouch_R_90_IP"), true, 0.45f, new Vector3(540, 280));

            // 4-Way Death states triggered cleanly when caught by Bacteria!
            WireDeathState(sm, "Death_F", GetClipOrNull(clips, "MOB1_M1_Stand_Relaxed_Death_F_IP"), 0, new Vector3(-220, -40));
            WireDeathState(sm, "Death_B", GetClipOrNull(clips, "MOB1_M1_Stand_Relaxed_Death_B_IP"), 1, new Vector3(-220, 40));
            WireDeathState(sm, "Death_L", GetClipOrNull(clips, "MOB1_M1_Stand_Relaxed_Death_L_IP"), 2, new Vector3(-220, 120));
            WireDeathState(sm, "Death_R", GetClipOrNull(clips, "MOB1_M1_Stand_Relaxed_Death_R_IP"), 3, new Vector3(-220, 200));

            // 4) Layer 1: Head/Neck-only AimOffset Override Layer (ZERO spine doubling, arms stay free!)
            if (clips.ContainsKey("MOB1_M1_Stand_Relaxed_Look_Center"))
            {
                AvatarMask headMask = BuildHeadOnlyMask();
                AnimatorControllerLayer lookLayer = new AnimatorControllerLayer
                {
                    name = "AimOffset",
                    stateMachine = new AnimatorStateMachine { name = "AimOffsetSM" },
                    avatarMask = headMask,
                    blendingMode = AnimatorLayerBlendingMode.Override,
                    defaultWeight = 0.72f
                };
                AssetDatabase.AddObjectToAsset(lookLayer.stateMachine, ctrl);
                ctrl.AddLayer(lookLayer);

                BlendTree standLook = NewSubBlendTree(ctrl, "StandLookBT", BlendTreeType.SimpleDirectional2D, "LookYaw", "LookPitch");
                AddChild(standLook, clips, "MOB1_M1_Stand_Relaxed_Look_Center", 0f, 0f);
                AddChild(standLook, clips, "MOB1_M1_Stand_Relaxed_Look_U90", 0f, 1f);
                AddChild(standLook, clips, "MOB1_M1_Stand_Relaxed_Look_D90", 0f, -1f);
                AddChild(standLook, clips, "MOB1_M1_Stand_Relaxed_Look_L90", -1f, 0f);
                AddChild(standLook, clips, "MOB1_M1_Stand_Relaxed_Look_R90", 1f, 0f);

                BlendTree crouchLook = NewSubBlendTree(ctrl, "CrouchLookBT", BlendTreeType.SimpleDirectional2D, "LookYaw", "LookPitch");
                AddChild(crouchLook, clips, "MOB1_M1_Crouch_Look_Center", 0f, 0f);
                AddChild(crouchLook, clips, "MOB1_M1_Crouch_Look_U90", 0f, 1f);
                AddChild(crouchLook, clips, "MOB1_M1_Crouch_Look_D90", 0f, -1f);
                AddChild(crouchLook, clips, "MOB1_M1_Crouch_Look_L90", -1f, 0f);
                AddChild(crouchLook, clips, "MOB1_M1_Crouch_Look_R90", 1f, 0f);

                AnimatorState sl = lookLayer.stateMachine.AddState("StandLook", new Vector3(240, 40));
                sl.motion = standLook;
                lookLayer.stateMachine.defaultState = sl;
                AnimatorState cl = lookLayer.stateMachine.AddState("CrouchLook", new Vector3(240, 140));
                cl.motion = crouchLook;

                var lc1 = sl.AddTransition(cl);
                lc1.hasExitTime = false; lc1.duration = 0.15f;
                lc1.AddCondition(AnimatorConditionMode.If, 0f, "Crouching");
                var lc2 = cl.AddTransition(sl);
                lc2.hasExitTime = false; lc2.duration = 0.15f;
                lc2.AddCondition(AnimatorConditionMode.IfNot, 0f, "Crouching");
            }

            EditorUtility.SetDirty(ctrl);
            AssetDatabase.SaveAssets();
            Debug.Log($"[Phase-5f][MoCap] Built '{ControllerPath}' with {loadedClipCount}/53 Mobility Pro Humanoid clips!");
            return AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
        }

        private static AvatarMask BuildHeadOnlyMask()
        {
            AvatarMask existing = AssetDatabase.LoadAssetAtPath<AvatarMask>(HeadMaskPath);
            if (existing != null) AssetDatabase.DeleteAsset(HeadMaskPath);

            AvatarMask mask = new AvatarMask();
            foreach (AvatarMaskBodyPart part in Enum.GetValues(typeof(AvatarMaskBodyPart)))
            {
                if (part == AvatarMaskBodyPart.LastBodyPart) continue;
                mask.SetHumanoidBodyPartActive(part, part == AvatarMaskBodyPart.Head);
            }
            AssetDatabase.CreateAsset(mask, HeadMaskPath);
            AssetDatabase.SaveAssets();
            return AssetDatabase.LoadAssetAtPath<AvatarMask>(HeadMaskPath);
        }

        private static Avatar LoadAvatarSubAsset(string fbxPath)
        {
            UnityEngine.Object[] assets = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            if (assets == null) return null;
            for (int i = 0; i < assets.Length; i++)
                if (assets[i] is Avatar a) return a;
            return null;
        }

        private static AnimationClip ImportAndLoadClip(string fbxPath, Avatar masterAvatar, bool loop)
        {
            if (!File.Exists(fbxPath)) return null;
            ModelImporter imp = AssetImporter.GetAtPath(fbxPath) as ModelImporter;
            if (imp == null) return null;

            bool dirty = false;
            if (imp.animationType != ModelImporterAnimationType.Human) { imp.animationType = ModelImporterAnimationType.Human; dirty = true; }
            if (imp.avatarSetup != ModelImporterAvatarSetup.CopyFromOther) { imp.avatarSetup = ModelImporterAvatarSetup.CopyFromOther; dirty = true; }
            if (imp.sourceAvatar != masterAvatar) { imp.sourceAvatar = masterAvatar; dirty = true; }
            if (imp.materialImportMode != ModelImporterMaterialImportMode.None) { imp.materialImportMode = ModelImporterMaterialImportMode.None; dirty = true; }
            if (imp.importCameras) { imp.importCameras = false; dirty = true; }
            if (imp.importLights) { imp.importLights = false; dirty = true; }
            if (imp.importBlendShapes) { imp.importBlendShapes = false; dirty = true; }
            if (imp.isReadable) { imp.isReadable = false; dirty = true; }
            if (imp.animationCompression != ModelImporterAnimationCompression.Optimal) { imp.animationCompression = ModelImporterAnimationCompression.Optimal; dirty = true; }

            ModelImporterClipAnimation[] curClips = imp.clipAnimations;
            if (curClips == null || curClips.Length == 0) curClips = imp.defaultClipAnimations;
            if (curClips != null && curClips.Length > 0)
            {
                for (int i = 0; i < curClips.Length; i++)
                {
                    var c = curClips[i];
                    if (c.loopTime != loop || !c.lockRootRotation || !c.lockRootHeightY || !c.lockRootPositionXZ ||
                        !c.keepOriginalOrientation || !c.keepOriginalPositionY || !c.keepOriginalPositionXZ)
                    {
                        c.loopTime = loop;
                        c.loopPose = loop;
                        c.lockRootRotation = true;
                        c.lockRootHeightY = true;
                        c.lockRootPositionXZ = true;
                        c.keepOriginalOrientation = true;
                        c.keepOriginalPositionY = true;
                        c.keepOriginalPositionXZ = true;
                        curClips[i] = c;
                        dirty = true;
                    }
                }
                if (dirty) imp.clipAnimations = curClips;
            }
            if (dirty) imp.SaveAndReimport();

            UnityEngine.Object[] objs = AssetDatabase.LoadAllAssetsAtPath(fbxPath);
            if (objs == null) return null;
            for (int i = 0; i < objs.Length; i++)
            {
                if (objs[i] is AnimationClip clip && !clip.name.StartsWith("__preview__", StringComparison.Ordinal))
                    return clip;
            }
            return null;
        }

        private static BlendTree NewSubBlendTree(AnimatorController ctrl, string name, BlendTreeType type, string px, string py)
        {
            BlendTree bt = new BlendTree
            {
                name = name,
                blendType = type,
                blendParameter = px,
                blendParameterY = py,
                useAutomaticThresholds = false
            };
            AssetDatabase.AddObjectToAsset(bt, ctrl);
            return bt;
        }

        private static void AddChild(BlendTree bt, Dictionary<string, AnimationClip> clips, string key, float x, float y)
        {
            if (clips.TryGetValue(key, out AnimationClip c) && c != null)
                bt.AddChild(c, new Vector2(x, y));
        }

        private static void AddRing8(BlendTree bt, Dictionary<string, AnimationClip> clips, float r,
            string f, string b, string l, string rt, string fl, string fr, string bl, string br)
        {
            float d = r * 0.7071f;
            AddChild(bt, clips, f, 0f, r);
            AddChild(bt, clips, b, 0f, -r);
            AddChild(bt, clips, l, -r, 0f);
            AddChild(bt, clips, rt, r, 0f);
            AddChild(bt, clips, fl, -d, d);
            AddChild(bt, clips, fr, d, d);
            AddChild(bt, clips, bl, -d, -d);
            AddChild(bt, clips, br, d, -d);
        }

        private static AnimationClip GetClipOrNull(Dictionary<string, AnimationClip> clips, string key)
        {
            return clips.TryGetValue(key, out AnimationClip c) ? c : null;
        }

        private static void WireTurnState(AnimatorStateMachine sm, AnimatorState home, string stateName, AnimationClip clip, bool crouch, float turnThreshold, Vector3 pos)
        {
            if (clip == null) return;
            AnimatorState st = sm.AddState(stateName, pos);
            st.motion = clip;

            var tIn = home.AddTransition(st);
            tIn.hasExitTime = false; tIn.duration = 0.14f;
            tIn.AddCondition(AnimatorConditionMode.Less, 0.12f, "Speed");
            tIn.AddCondition(crouch ? AnimatorConditionMode.If : AnimatorConditionMode.IfNot, 0f, "Crouching");
            tIn.AddCondition(turnThreshold < 0f ? AnimatorConditionMode.Less : AnimatorConditionMode.Greater, turnThreshold, "TurnRate");

            var tDone = st.AddTransition(home);
            tDone.hasExitTime = true; tDone.exitTime = 0.85f; tDone.duration = 0.16f;

            var tMove = st.AddTransition(home);
            tMove.hasExitTime = false; tMove.duration = 0.10f;
            tMove.AddCondition(AnimatorConditionMode.Greater, 0.25f, "Speed");
        }

        private static void WireDeathState(AnimatorStateMachine sm, string stateName, AnimationClip clip, int variant, Vector3 pos)
        {
            if (clip == null) return;
            AnimatorState st = sm.AddState(stateName, pos);
            st.motion = clip;

            var t = sm.AddAnyStateTransition(st);
            t.hasExitTime = false;
            t.duration = 0.14f;
            t.canTransitionToSelf = false;
            t.AddCondition(AnimatorConditionMode.If, 0f, "IsDead");
            t.AddCondition(AnimatorConditionMode.Equals, variant, "DeathVariant");
        }
    }
}
