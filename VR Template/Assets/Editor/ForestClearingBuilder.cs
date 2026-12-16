using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace VRHeartbeatStudy.Editor
{
    /// <summary>
    /// Deterministic procedural asset and scene builder for the VR Heartbeat Biofeedback Study.
    /// Generates persistent Built-in RP shaders/materials/textures/meshes/prefabs and builds
    /// Assets/Scenes/ForestClearingStudy.unity for Meta Quest 3S and Desktop Preview.
    /// </summary>
    public static class ForestClearingBuilder
    {
        private const string RootEnvDir = "Assets/Environment";
        private const string TexDir = RootEnvDir + "/Textures";
        private const string MatDir = RootEnvDir + "/Materials";
        private const string MeshDir = RootEnvDir + "/Meshes";
        private const string PrefabDir = RootEnvDir + "/Prefabs";
        private const string ScenePath = "Assets/Scenes/ForestClearingStudy.unity";
        private const string TestScenePath = "Assets/Scenes/PolarH10TestScene.unity";

        private struct MeshBuilder
        {
            public List<Vector3> Verts;
            public List<Vector3> Normals;
            public List<Vector2> UVs;
            public List<Color> Colors;
            public List<int> Tris;

            public static MeshBuilder Create()
            {
                return new MeshBuilder
                {
                    Verts = new List<Vector3>(2048),
                    Normals = new List<Vector3>(2048),
                    UVs = new List<Vector2>(2048),
                    Colors = new List<Color>(2048),
                    Tris = new List<int>(4096)
                };
            }

            public Mesh ToMesh(string name, bool recalculateNormals = false)
            {
                Mesh m = new Mesh { name = name };
                if (Verts.Count > 65000)
                    m.indexFormat = IndexFormat.UInt32;
                m.SetVertices(Verts);
                m.SetUVs(0, UVs);
                m.SetColors(Colors);
                m.SetTriangles(Tris, 0);
                if (recalculateNormals || Normals.Count != Verts.Count)
                    m.RecalculateNormals();
                else
                    m.SetNormals(Normals);
                m.RecalculateBounds();
                m.RecalculateTangents();
                return m;
            }
        }

        [MenuItem("VR Study/Build Forest Clearing Study Scene")]
        public static void BuildForestClearingScene()
        {
            EnsureDirectories();
            System.Random rng = new System.Random(42071);

            // 1. Procedural Textures & Normal Maps (high-res + anisotropic for crisp VR ground/bark) & Audio Importers
            ConfigureHeartbeatAudioImporters();
            Texture2D meadowTex = CreateAndSaveTexture("MeadowDetail.png", 1024, 1024, false, TextureWrapMode.Repeat, GenerateMeadowDetailTexture);
            Texture2D meadowNormal = CreateAndSaveNormalMap("MeadowDetail_Normal.png", 1024, 1024, 4.2f, ComputeMeadowHeight);

            Texture2D birchTex = CreateAndSaveTexture("BirchBark.png", 1024, 1024, false, TextureWrapMode.Repeat, GenerateBirchBarkTexture);
            Texture2D birchNormal = CreateAndSaveNormalMap("BirchBark_Normal.png", 1024, 1024, 4.2f, ComputeBirchBarkHeight);

            Texture2D pineTex = CreateAndSaveTexture("PineBark.png", 1024, 1024, false, TextureWrapMode.Repeat, GeneratePineBarkTexture);
            Texture2D pineNormal = CreateAndSaveNormalMap("PineBark_Normal.png", 1024, 1024, 5.4f, ComputePineBarkHeight);

            Texture2D rockTex = CreateAndSaveTexture("MossyRock.png", 512, 512, false, TextureWrapMode.Repeat, GenerateMossyRockTexture);
            Texture2D rockNormal = CreateAndSaveNormalMap("MossyRock_Normal.png", 512, 512, 4.6f, ComputeRockHeight);

            Texture2D woodTex = CreateAndSaveTexture("WeatheredWood.png", 512, 512, false, TextureWrapMode.Repeat, GenerateWeatheredWoodTexture);
            Texture2D woodNormal = CreateAndSaveNormalMap("WeatheredWood_Normal.png", 512, 512, 3.6f, ComputeWeatheredWoodHeight);

            Texture2D birchLeafSprig = CreateAndSaveCutoutSprigTexture("BirchLeafSprig.png", 512, 512, GenerateBirchLeafSprigTexture);
            Texture2D oakLeafSprig = CreateAndSaveCutoutSprigTexture("OakLeafSprig.png", 512, 512, GenerateOakLeafSprigTexture);
            Texture2D pineNeedleBough = CreateAndSaveCutoutSprigTexture("PineNeedleBough.png", 512, 512, GeneratePineNeedleBoughTexture);

            Texture2D glowTex = CreateAndSaveTexture("SoftGlowParticle.png", 128, 128, true, TextureWrapMode.Clamp, GenerateSoftGlowTexture);
            Texture2D cloudClusterTex = CreateAndSaveTexture("CloudPuffCluster.png", 256, 256, true, TextureWrapMode.Clamp, GenerateCloudClusterTexture);
            Texture2D heartTex = CreateAndSaveTexture("HeartIconHUD.png", 256, 256, true, TextureWrapMode.Clamp, GenerateHeartIconTexture);

            // 2. Materials
            Material groundMat = CreateOrUpdateMaterial("ClearingGroundMat.mat", "Custom/VRStudy/VertexColorGround", m =>
            {
                m.SetTexture("_MainTex", meadowTex);
                m.SetTextureScale("_MainTex", new Vector2(52f, 52f));
                m.SetTexture("_BumpMap", meadowNormal);
                m.SetTextureScale("_BumpMap", new Vector2(52f, 52f));
                m.SetFloat("_BumpScale", 0.85f);
                m.SetColor("_Color", Color.white);
                m.SetFloat("_DetailStrength", 0.62f);
                m.SetFloat("_Glossiness", 0.04f);
                m.SetFloat("_Metallic", 0f);
            });

            Material foliageMat = CreateOrUpdateMaterial("SunlitFoliageMat.mat", "Custom/VRStudy/SunlitFoliage", m =>
            {
                m.enableInstancing = true;
                m.SetColor("_Color", Color.white);
                m.SetFloat("_Glossiness", 0.06f);
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_WindSpeed", 1.25f);
                m.SetFloat("_WindStrength", 0.055f);
                m.SetColor("_TranslucencyColor", new Color(0.45f, 0.68f, 0.22f, 1f));
                m.SetFloat("_TranslucencyStrength", 0.055f);
            });

            Material birchLeavesMat = CreateOrUpdateMaterial("BirchLeavesMat.mat", "Custom/VRStudy/RealisticFoliageCutout", m =>
            {
                m.enableInstancing = true;
                m.SetTexture("_MainTex", birchLeafSprig);
                m.SetColor("_Color", Color.white);
                m.SetFloat("_Cutoff", 0.40f);
                m.SetFloat("_Glossiness", 0.08f);
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_WindSpeed", 1.35f);
                m.SetFloat("_WindStrength", 0.065f);
                m.SetColor("_TranslucencyColor", new Color(0.55f, 0.78f, 0.25f, 1f));
                m.SetFloat("_TranslucencyStrength", 0.08f);
            });

            Material oakLeavesMat = CreateOrUpdateMaterial("OakLeavesMat.mat", "Custom/VRStudy/RealisticFoliageCutout", m =>
            {
                m.enableInstancing = true;
                m.SetTexture("_MainTex", oakLeafSprig);
                m.SetColor("_Color", Color.white);
                m.SetFloat("_Cutoff", 0.42f);
                m.SetFloat("_Glossiness", 0.08f);
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_WindSpeed", 1.15f);
                m.SetFloat("_WindStrength", 0.055f);
                m.SetColor("_TranslucencyColor", new Color(0.45f, 0.70f, 0.20f, 1f));
                m.SetFloat("_TranslucencyStrength", 0.07f);
            });

            Material pineBoughsMat = CreateOrUpdateMaterial("PineBoughsMat.mat", "Custom/VRStudy/RealisticFoliageCutout", m =>
            {
                m.enableInstancing = true;
                m.SetTexture("_MainTex", pineNeedleBough);
                m.SetColor("_Color", Color.white);
                m.SetFloat("_Cutoff", 0.38f);
                m.SetFloat("_Glossiness", 0.06f);
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_WindSpeed", 1.05f);
                m.SetFloat("_WindStrength", 0.042f);
                m.SetColor("_TranslucencyColor", new Color(0.32f, 0.56f, 0.22f, 1f));
                m.SetFloat("_TranslucencyStrength", 0.05f);
            });

            Material grassMat = CreateOrUpdateMaterial("MeadowGrassMat.mat", "Custom/VRStudy/GrassBlades", m =>
            {
                m.enableInstancing = true;
                m.SetColor("_Color", Color.white);
                m.SetFloat("_Glossiness", 0.04f);
                m.SetFloat("_Metallic", 0f);
                m.SetFloat("_WindSpeed", 1.65f);
                m.SetFloat("_WindStrength", 0.08f);
                m.SetFloat("_SubsurfaceStrength", 0.04f);
            });

            Material birchBarkMat = CreateOrUpdateMaterial("BirchBarkMat.mat", "Custom/VRStudy/MatteLit", m =>
            {
                m.enableInstancing = true;
                m.SetTexture("_MainTex", birchTex);
                m.SetTextureScale("_MainTex", new Vector2(1f, 3.2f));
                m.SetTexture("_BumpMap", birchNormal);
                m.SetTextureScale("_BumpMap", new Vector2(1f, 3.2f));
                m.SetFloat("_BumpScale", 0.85f);
                m.EnableKeyword("_NORMALMAP");
                m.SetColor("_Color", Color.white);
                m.SetFloat("_Glossiness", 0.12f);
                m.SetFloat("_Metallic", 0f);
            });

            Material pineBarkMat = CreateOrUpdateMaterial("PineBarkMat.mat", "Custom/VRStudy/MatteLit", m =>
            {
                m.enableInstancing = true;
                m.SetTexture("_MainTex", pineTex);
                m.SetTextureScale("_MainTex", new Vector2(1.4f, 3.2f));
                m.SetTexture("_BumpMap", pineNormal);
                m.SetTextureScale("_BumpMap", new Vector2(1.4f, 3.2f));
                m.SetFloat("_BumpScale", 1.20f);
                m.EnableKeyword("_NORMALMAP");
                m.SetColor("_Color", Color.white);
                m.SetFloat("_Glossiness", 0.08f);
                m.SetFloat("_Metallic", 0f);
            });

            Material mossyRockMat = CreateOrUpdateMaterial("MossyRockMat.mat", "Custom/VRStudy/VertexColorGround", m =>
            {
                m.enableInstancing = true;
                m.SetTexture("_MainTex", rockTex);
                m.SetTextureScale("_MainTex", new Vector2(3.5f, 3.5f));
                m.SetTexture("_BumpMap", rockNormal);
                m.SetTextureScale("_BumpMap", new Vector2(3.5f, 3.5f));
                m.SetFloat("_BumpScale", 1.05f);
                m.SetColor("_Color", Color.white);
                m.SetFloat("_DetailStrength", 0.46f);
                m.SetFloat("_Glossiness", 0.14f);
                m.SetFloat("_Metallic", 0f);
            });

            Material weatheredWoodMat = CreateOrUpdateMaterial("WeatheredWoodMat.mat", "Custom/VRStudy/MatteLit", m =>
            {
                m.enableInstancing = true;
                m.SetTexture("_MainTex", woodTex);
                m.SetTextureScale("_MainTex", new Vector2(2.2f, 1.4f));
                m.SetTexture("_BumpMap", woodNormal);
                m.SetTextureScale("_BumpMap", new Vector2(2.2f, 1.4f));
                m.SetFloat("_BumpScale", 0.72f);
                m.EnableKeyword("_NORMALMAP");
                m.SetColor("_Color", new Color(0.84f, 0.74f, 0.62f, 1f));
                m.SetFloat("_Glossiness", 0.14f);
                m.SetFloat("_Metallic", 0f);
            });

            Material skyboxMat = CreateOrUpdateMaterial("ForestSkyboxMat.mat", "Skybox/Procedural", m =>
            {
                m.SetFloat("_SunDisk", 2f);
                m.SetFloat("_SunSize", 0.045f);
                m.SetFloat("_SunSizeConvergence", 6.0f);
                m.SetFloat("_AtmosphereThickness", 0.78f);
                m.SetColor("_SkyTint", new Color(0.48f, 0.72f, 0.96f, 1f));
                m.SetColor("_GroundColor", new Color(0.24f, 0.34f, 0.20f, 1f));
                m.SetFloat("_Exposure", 1.05f);
            });

            Material sunShaftMat = CreateOrUpdateMaterial("SunShaftMat.mat", "Custom/VRStudy/SunShaft", m =>
            {
                m.SetColor("_Color", new Color(1.0f, 0.95f, 0.80f, 0.105f));
                m.SetFloat("_EdgeFade", 2.2f);
                m.SetFloat("_ShimmerSpeed", 0.45f);
            });

            Material pollenMat = CreateOrUpdateMaterial("PollenMoteMat.mat", "Particles/Standard Unlit", m =>
            {
                ConfigureTransparentParticleMaterial(m, glowTex, new Color(1.0f, 0.96f, 0.80f, 0.55f), additive: true);
            });

            Material cloudMat = CreateOrUpdateMaterial("CloudMat.mat", "Particles/Standard Unlit", m =>
            {
                ConfigureTransparentParticleMaterial(m, cloudClusterTex, new Color(1.0f, 1.0f, 1.0f, 0.70f), additive: false);
            });

            Material avatarSkinMat = CreateOrUpdateMaterial("AvatarNeutralMat.mat", "Custom/VRStudy/MatteLit", m =>
            {
                m.enableInstancing = true;
                m.DisableKeyword("_NORMALMAP");
                m.SetColor("_Color", new Color(0.70f, 0.58f, 0.50f, 1f));
                m.SetFloat("_Glossiness", 0.10f);
                m.SetFloat("_Metallic", 0f);
            });

            Material avatarClothMat = CreateOrUpdateMaterial("AvatarClothingMat.mat", "Custom/VRStudy/MatteLit", m =>
            {
                m.enableInstancing = true;
                m.DisableKeyword("_NORMALMAP");
                m.SetColor("_Color", new Color(0.28f, 0.35f, 0.33f, 1f));
                m.SetFloat("_Glossiness", 0.08f);
                m.SetFloat("_Metallic", 0f);
            });

            Material vignetteMat = CreateOrUpdateMaterial("PeripheralVignetteMat.mat", "Custom/VRStudy/PeripheralHeartbeatVignette", m =>
            {
                m.SetFloat("_PulseAmount", 0f);
                m.SetFloat("_SystolicWave", 0f);
                m.SetFloat("_Visibility", 0f);
                m.SetFloat("_RestBlurStrength", 0.06f);
                m.SetFloat("_PeakBlurStrength", 0.90f);
                m.SetFloat("_BlurSpreadScale", 1.0f);
                m.SetFloat("_RestDarkening", 0.02f);
                m.SetFloat("_PeakDarkening", 0.22f);
                m.SetFloat("_RestDesaturation", 0.01f);
                m.SetFloat("_PeakDesaturation", 0.18f);
                m.SetFloat("_InnerRadius", 0.62f);
                m.SetFloat("_OuterRadius", 1.16f);
                m.SetFloat("_PulseInwardReach", 0.09f);
                m.SetFloat("_OrganicNoiseAmount", 0.14f);
                m.SetFloat("_AspectCompensation", 0.86f);
            });

            Material qPanelMat = CreateOrUpdateMaterial("QuestionnairePanelMat.mat", "Sprites/Default", m =>
            {
                m.SetColor("_Color", new Color(0.065f, 0.092f, 0.125f, 1.0f));
                m.renderQueue = 2950;
            });

            Material qAccentMat = CreateOrUpdateMaterial("QuestionnaireAccentMat.mat", "Sprites/Default", m =>
            {
                m.SetColor("_Color", new Color(0.22f, 0.74f, 0.56f, 1.0f));
                m.renderQueue = 2960;
            });

            // 3. Persistent Meshes & Prefabs
            Mesh groundMesh = SaveMeshAsset("ClearingGround.asset", BuildGroundMesh());

            Mesh pineTrunkMesh = SaveMeshAsset("PineTree_Trunk.asset", BuildPineTrunkMesh(farLod: false));
            Mesh pineFoliageMesh = SaveMeshAsset("PineTree_Foliage.asset", BuildPineFoliageMesh(rng, farLod: false));
            GameObject pinePrefab = SaveTwoPartTreePrefab("PineTree.prefab", pineTrunkMesh, pineBarkMat, pineFoliageMesh, pineBoughsMat);

            Mesh pineTrunkFarMesh = SaveMeshAsset("PineTree_Far_Trunk.asset", BuildPineTrunkMesh(farLod: true));
            Mesh pineFoliageFarMesh = SaveMeshAsset("PineTree_Far_Foliage.asset", BuildPineFoliageMesh(rng, farLod: true));
            GameObject pineFarPrefab = SaveTwoPartTreePrefab("PineTree_Far.prefab", pineTrunkFarMesh, pineBarkMat, pineFoliageFarMesh, pineBoughsMat);

            Mesh birchTrunkMesh = SaveMeshAsset("BirchTree_Trunk.asset", BuildBirchTrunkMesh(farLod: false));
            Mesh birchFoliageMesh = SaveMeshAsset("BirchTree_Foliage.asset", BuildBirchFoliageMesh(rng, farLod: false));
            GameObject birchPrefab = SaveTwoPartTreePrefab("BirchTree.prefab", birchTrunkMesh, birchBarkMat, birchFoliageMesh, birchLeavesMat);

            Mesh birchTrunkFarMesh = SaveMeshAsset("BirchTree_Far_Trunk.asset", BuildBirchTrunkMesh(farLod: true));
            Mesh birchFoliageFarMesh = SaveMeshAsset("BirchTree_Far_Foliage.asset", BuildBirchFoliageMesh(rng, farLod: true));
            GameObject birchFarPrefab = SaveTwoPartTreePrefab("BirchTree_Far.prefab", birchTrunkFarMesh, birchBarkMat, birchFoliageFarMesh, birchLeavesMat);

            Mesh oakTrunkMesh = SaveMeshAsset("BroadleafTree_Trunk.asset", BuildBroadleafTrunkMesh(farLod: false));
            Mesh oakFoliageMesh = SaveMeshAsset("BroadleafTree_Foliage.asset", BuildBroadleafFoliageMesh(rng, farLod: false));
            GameObject oakPrefab = SaveTwoPartTreePrefab("BroadleafTree.prefab", oakTrunkMesh, pineBarkMat, oakFoliageMesh, oakLeavesMat);

            Mesh oakTrunkFarMesh = SaveMeshAsset("BroadleafTree_Far_Trunk.asset", BuildBroadleafTrunkMesh(farLod: true));
            Mesh oakFoliageFarMesh = SaveMeshAsset("BroadleafTree_Far_Foliage.asset", BuildBroadleafFoliageMesh(rng, farLod: true));
            GameObject oakFarPrefab = SaveTwoPartTreePrefab("BroadleafTree_Far.prefab", oakTrunkFarMesh, pineBarkMat, oakFoliageFarMesh, oakLeavesMat);

            Mesh rockMeshA = SaveMeshAsset("MossyRock_A.asset", BuildMossyRockMesh("MossyRock_A", 101, 1.0f, 0.65f, 0.88f));
            Mesh rockMeshB = SaveMeshAsset("MossyRock_B.asset", BuildMossyRockMesh("MossyRock_B", 202, 1.25f, 0.52f, 1.05f));
            Mesh bushMesh = SaveMeshAsset("ForestBush.asset", BuildBushMesh(rng));
            Mesh fernMesh = SaveMeshAsset("FernCluster.asset", BuildFernClusterMesh(rng));
            Mesh logMesh = SaveMeshAsset("FallenLog.asset", BuildFallenLogMesh());
            Mesh stoneMesh = SaveMeshAsset("SteppingStone.asset", BuildSteppingStoneMesh());
            Mesh shaftMesh = SaveMeshAsset("SunShaftCone.asset", BuildSunShaftConeMesh());
            Mesh benchMesh = SaveMeshAsset("ForestBench.asset", BuildBenchMesh());
            GameObject benchPrefab = SaveSingleMeshPrefab("ForestBench.prefab", benchMesh, weatheredWoodMat, addCollider: true);

            Mesh leftHandMesh = SaveMeshAsset("AvatarHand_Left.asset", BuildStylizedHandMesh(-1f));
            Mesh rightHandMesh = SaveMeshAsset("AvatarHand_Right.asset", BuildStylizedHandMesh(1f));
            Mesh torsoMesh = SaveMeshAsset("AvatarTorso.asset", BuildFirstPersonTorsoMesh());

            List<Mesh> grassChunkMeshes = BuildMeadowGrassChunks(rng);
            List<Mesh> flowerChunkMeshes = BuildWildflowerChunks(rng);

            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();

            // 4. Create Fresh Study Scene
            Scene scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            scene.name = "ForestClearingStudy";

            // Lighting & Atmosphere
            GameObject sunGo = new GameObject("SunLight");
            Light sun = sunGo.AddComponent<Light>();
            sun.type = LightType.Directional;
            sun.color = new Color(1.0f, 0.95f, 0.87f);
            sun.intensity = 1.12f;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.62f;
            sun.shadowBias = 0.04f;
            sun.shadowNormalBias = 0.35f;
            sunGo.transform.rotation = Quaternion.Euler(38f, 132f, 0f);

            RenderSettings.skybox = skyboxMat;
            RenderSettings.sun = sun;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = new Color(0.48f, 0.66f, 0.86f);
            RenderSettings.ambientEquatorColor = new Color(0.39f, 0.50f, 0.33f);
            RenderSettings.ambientGroundColor = new Color(0.18f, 0.22f, 0.14f);
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.ExponentialSquared;
            RenderSettings.fogColor = new Color(0.76f, 0.85f, 0.92f);
            RenderSettings.fogDensity = 0.0052f;

            // Environment Root
            GameObject envRoot = new GameObject("ForestEnvironment");

            // Terrain Mesh
            GameObject groundGo = new GameObject("ClearingGround");
            groundGo.transform.SetParent(envRoot.transform);
            groundGo.isStatic = true;
            groundGo.AddComponent<MeshFilter>().sharedMesh = groundMesh;
            MeshRenderer groundRenderer = groundGo.AddComponent<MeshRenderer>();
            groundRenderer.sharedMaterial = groundMat;
            groundRenderer.shadowCastingMode = ShadowCastingMode.Off;
            groundRenderer.receiveShadows = true;
            groundGo.AddComponent<MeshCollider>().sharedMesh = groundMesh;

            // Grass & Wildflower Spatial Chunks
            GameObject foliageRoot = new GameObject("MeadowFoliage");
            foliageRoot.transform.SetParent(envRoot.transform);
            for (int i = 0; i < grassChunkMeshes.Count; i++)
            {
                GameObject chunk = new GameObject($"GrassChunk_{i}");
                chunk.transform.SetParent(foliageRoot.transform);
                chunk.isStatic = true;
                chunk.AddComponent<MeshFilter>().sharedMesh = grassChunkMeshes[i];
                MeshRenderer mr = chunk.AddComponent<MeshRenderer>();
                mr.sharedMaterial = grassMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;
            }
            for (int i = 0; i < flowerChunkMeshes.Count; i++)
            {
                GameObject chunk = new GameObject($"WildflowerChunk_{i}");
                chunk.transform.SetParent(foliageRoot.transform);
                chunk.isStatic = true;
                chunk.AddComponent<MeshFilter>().sharedMesh = flowerChunkMeshes[i];
                MeshRenderer mr = chunk.AddComponent<MeshRenderer>();
                mr.sharedMaterial = grassMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = true;
            }

            // Trees (Inner sunlit clearing frame, Mid forest, Outer hillside backdrop with distance-tiered meshes)
            PlaceClearingForest(envRoot.transform, rng, pinePrefab, birchPrefab, oakPrefab, pineFarPrefab, birchFarPrefab, oakFarPrefab);

            // Natural Props & Calming Details
            PlaceClearingProps(envRoot.transform, rng, rockMeshA, rockMeshB, mossyRockMat, bushMesh, foliageMat, fernMesh, grassMat, logMesh, pineBarkMat, stoneMesh, benchPrefab);

            // Sun Shafts & Atmospheric Particles
            PlaceSunShaftsAndParticles(envRoot.transform, shaftMesh, sunShaftMat, pollenMat, cloudMat);

            // 5. Study Player Rig & First-Person Avatar
            GameObject rigGo = BuildStudyPlayerRig(leftHandMesh, rightHandMesh, torsoMesh, avatarSkinMat, avatarClothMat, vignetteMat, out StudyEnvironmentRig envRig, out PeripheralHeartbeatVignette peripheralVignette);

            // 6. Study Anchors (Spawn, Future Gaze Task Zone, Post-Condition VR Questionnaire Board)
            BuildStudyAnchors(qPanelMat, qAccentMat, envRig, envRoot, out InVRQuestionnaireDisplay questionnaireDisplay, out ControllerPointerTargetTask pointerTargetTask);

            // 7. Study Systems (Polar Receiver, Feedback Controller, Protocol Config, Session Manager, Data Logger)
            BuildStudySystems(envRig, peripheralVignette, questionnaireDisplay, pointerTargetTask);

            // 8. Save Scene & Configure Build Settings
            if (!Directory.Exists("Assets/Scenes"))
                Directory.CreateDirectory("Assets/Scenes");

            EditorSceneManager.SaveScene(scene, ScenePath);
            UpdateBuildSettings();
            AssetDatabase.SaveAssets();

            Debug.Log($"[ForestClearingBuilder] Built and saved '{ScenePath}' successfully.");
        }

        private static void ConfigureHeartbeatAudioImporters()
        {
            string[] guids = AssetDatabase.FindAssets("t:AudioClip", new[] { "Assets/Resources/Audio/Heartbeats" });
            foreach (string guid in guids)
            {
                string assetPath = AssetDatabase.GUIDToAssetPath(guid);
                AudioImporter importer = AssetImporter.GetAtPath(assetPath) as AudioImporter;
                if (importer == null) continue;

                bool changed = false;
                if (!importer.forceToMono)
                {
                    importer.forceToMono = true;
                    changed = true;
                }

                AudioImporterSampleSettings settings = importer.defaultSampleSettings;
                if (settings.loadType != AudioClipLoadType.DecompressOnLoad ||
                    settings.compressionFormat != AudioCompressionFormat.PCM)
                {
                    settings.loadType = AudioClipLoadType.DecompressOnLoad;
                    settings.compressionFormat = AudioCompressionFormat.PCM;
                    importer.defaultSampleSettings = settings;
                    changed = true;
                }

                if (changed)
                {
                    importer.SaveAndReimport();
                }
            }
        }

        private static void EnsureDirectories()
        {
            string[] dirs = { RootEnvDir, TexDir, MatDir, MeshDir, PrefabDir, "Assets/Scenes" };
            foreach (string d in dirs)
            {
                if (!Directory.Exists(d))
                    Directory.CreateDirectory(d);
            }
        }

        private static void UpdateBuildSettings()
        {
            List<EditorBuildSettingsScene> scenes = new List<EditorBuildSettingsScene>
            {
                new EditorBuildSettingsScene(ScenePath, true)
            };
            if (File.Exists(TestScenePath))
            {
                scenes.Add(new EditorBuildSettingsScene(TestScenePath, true));
            }
            EditorBuildSettings.scenes = scenes.ToArray();
        }

        // =====================================================================
        // Ground Heightfield & Clearing Spatial Rules
        // =====================================================================
        public static float SampleGroundHeight(float x, float z)
        {
            float r = Mathf.Sqrt(x * x + z * z);
            if (r <= 9.0f) return 0f;

            // Gentle meadow roll between 9 m and 24 m
            float tMeadow = SmoothStep(9.0f, 24.0f, r);
            float undulation = (Mathf.Sin(x * 0.14f + 0.5f) * Mathf.Cos(z * 0.12f - 0.3f) +
                                0.45f * Mathf.Sin((x + z) * 0.09f)) * 0.28f * tMeadow;

            // Softly rising woodland hills beyond 24 m, lowered along +Z scenic vista
            float tHill = SmoothStep(24.0f, 84.0f, r);
            float angle = Mathf.Atan2(x, z);
            float radialRidge = 0.78f + 0.22f * Mathf.Sin(angle * 3.0f + 0.8f) + 0.14f * Mathf.Cos(angle * 5.0f - 0.4f);
            float hill = tHill * tHill * 10.5f * radialRidge;

            float forwardDot = Mathf.Clamp01(z / Mathf.Max(0.001f, r));
            float forwardCorridor = SmoothStep(0.45f, 0.96f, forwardDot);
            hill *= Mathf.Lerp(1.0f, 0.42f, forwardCorridor);

            return undulation + hill;
        }

        private static bool IsInForwardVistaCorridor(float x, float z, float minDistance)
        {
            float r = Mathf.Sqrt(x * x + z * z);
            if (r < 14.5f) return true;
            if (z > 0f)
            {
                float halfAngle = Mathf.Abs(Mathf.Atan2(x, z)) * Mathf.Rad2Deg;
                if (halfAngle <= 42f && r < minDistance)
                    return true;
            }
            return false;
        }

        private static float SmoothStep(float edge0, float edge1, float x)
        {
            float t = Mathf.Clamp01((x - edge0) / (edge1 - edge0));
            return t * t * (3f - 2f * t);
        }

        // =====================================================================
        // Procedural Textures
        // =====================================================================
        private static Texture2D CreateAndSaveTexture(
            string filename,
            int width,
            int height,
            bool alphaTransparency,
            TextureWrapMode wrapMode,
            Action<Color32[], int, int> fillPixels)
        {
            string assetPath = $"{TexDir}/{filename}";
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[width * height];
            fillPixels(pixels, width, height);
            tex.SetPixels32(pixels);
            tex.Apply();

            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = alphaTransparency;
                importer.wrapMode = wrapMode;
                importer.filterMode = FilterMode.Bilinear;
                importer.anisoLevel = wrapMode == TextureWrapMode.Repeat ? 4 : 1;
                importer.mipmapEnabled = !alphaTransparency;
                int androidMaxSize = filename == "MeadowDetail.png" ? 1024 : Mathf.Min(512, Mathf.Max(width, height));
                ConfigureAndroidAstcOverride(importer, androidMaxSize, TextureImporterFormat.ASTC_6x6);
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static void ConfigureAndroidAstcOverride(TextureImporter importer, int maxSize, TextureImporterFormat format)
        {
            TextureImporterPlatformSettings androidSettings = importer.GetPlatformTextureSettings("Android");
            androidSettings.name = "Android";
            androidSettings.overridden = true;
            androidSettings.maxTextureSize = maxSize;
            androidSettings.format = format;
            androidSettings.compressionQuality = 50;
            importer.SetPlatformTextureSettings(androidSettings);
        }

        private static Texture2D CreateAndSaveNormalMap(
            string filename,
            int width,
            int height,
            float bumpStrength,
            Func<float, float, float> heightFn)
        {
            string assetPath = $"{TexDir}/{filename}";
            float[] heights = new float[width * height];
            for (int y = 0; y < height; y++)
            {
                float v = (float)y / height;
                for (int x = 0; x < width; x++)
                {
                    float u = (float)x / width;
                    heights[y * width + x] = heightFn(u, v);
                }
            }

            Color32[] pixels = new Color32[width * height];
            for (int y = 0; y < height; y++)
            {
                int ym = (y - 1 + height) % height;
                int yp = (y + 1) % height;
                for (int x = 0; x < width; x++)
                {
                    int xm = (x - 1 + width) % width;
                    int xp = (x + 1) % width;
                    float dx = (heights[y * width + xp] - heights[y * width + xm]) * 0.5f;
                    float dy = (heights[yp * width + x] - heights[ym * width + x]) * 0.5f;
                    Vector3 n = new Vector3(-dx * bumpStrength, -dy * bumpStrength, 1.0f).normalized;
                    pixels[y * width + x] = new Color32(
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.x * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.y * 0.5f + 0.5f) * 255f), 0, 255),
                        (byte)Mathf.Clamp(Mathf.RoundToInt((n.z * 0.5f + 0.5f) * 255f), 0, 255),
                        255
                    );
                }
            }

            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            tex.SetPixels32(pixels);
            tex.Apply();
            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.NormalMap;
                importer.wrapMode = TextureWrapMode.Repeat;
                importer.filterMode = FilterMode.Bilinear;
                importer.anisoLevel = 4;
                importer.mipmapEnabled = true;
                ConfigureAndroidAstcOverride(importer, Mathf.Min(512, Mathf.Max(width, height)), TextureImporterFormat.ASTC_6x6);
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static Texture2D CreateAndSaveCutoutSprigTexture(
            string filename,
            int width,
            int height,
            Action<Color32[], int, int> fillPixels)
        {
            string assetPath = $"{TexDir}/{filename}";
            Texture2D tex = new Texture2D(width, height, TextureFormat.RGBA32, false);
            Color32[] pixels = new Color32[width * height];
            fillPixels(pixels, width, height);
            tex.SetPixels32(pixels);
            tex.Apply();

            File.WriteAllBytes(assetPath, tex.EncodeToPNG());
            UnityEngine.Object.DestroyImmediate(tex);

            AssetDatabase.ImportAsset(assetPath, ImportAssetOptions.ForceUpdate);
            TextureImporter importer = AssetImporter.GetAtPath(assetPath) as TextureImporter;
            if (importer != null)
            {
                importer.textureType = TextureImporterType.Default;
                importer.alphaIsTransparency = true;
                importer.wrapMode = TextureWrapMode.Clamp;
                importer.filterMode = FilterMode.Bilinear;
                importer.mipmapEnabled = true;
                importer.mipMapsPreserveCoverage = true;
                importer.alphaTestReferenceValue = 0.40f;
                ConfigureAndroidAstcOverride(importer, Mathf.Min(512, Mathf.Max(width, height)), TextureImporterFormat.ASTC_6x6);
                importer.SaveAndReimport();
            }
            return AssetDatabase.LoadAssetAtPath<Texture2D>(assetPath);
        }

        private static float PeriodicHash(int ix, int iy, int period, int seed)
        {
            int px = ((ix % period) + period) % period;
            int py = ((iy % period) + period) % period;
            uint h = (uint)(px * 374761393 + py * 668265263 + seed * 1442695041);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xFFFFu) / 65535f;
        }

        private static float PeriodicValueNoise(float u, float v, int period, int seed)
        {
            float fx = u * period;
            float fy = v * period;
            int x0 = Mathf.FloorToInt(fx);
            int y0 = Mathf.FloorToInt(fy);
            float tx = fx - x0;
            float ty = fy - y0;
            tx = tx * tx * (3f - 2f * tx);
            ty = ty * ty * (3f - 2f * ty);

            float a = PeriodicHash(x0, y0, period, seed);
            float b = PeriodicHash(x0 + 1, y0, period, seed);
            float c = PeriodicHash(x0, y0 + 1, period, seed);
            float d = PeriodicHash(x0 + 1, y0 + 1, period, seed);
            return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
        }

        private static void GenerateMeadowDetailTexture(Color32[] pixels, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / w;
                    float macroPatch = PeriodicValueNoise(u, v, 6, 11);
                    float cloverPatch = PeriodicValueNoise(u, v, 18, 29);
                    // Criss-crossed organic grass turf blades + fine soil flecks
                    float strandA = PeriodicValueNoise(u * 2.4f + v * 0.6f, v * 0.45f, 36, 47);
                    float strandB = PeriodicValueNoise(u * 0.50f, v * 2.6f - u * 0.55f, 40, 61);
                    float microSpeck = PeriodicValueNoise(u, v, 96, 71);

                    float blades = Mathf.Max(strandA, strandB);
                    float turf = 0.44f
                        + (macroPatch - 0.5f) * 0.14f
                        + (cloverPatch - 0.5f) * 0.12f
                        + (blades - 0.5f) * 0.20f
                        + (microSpeck - 0.5f) * 0.08f;

                    float warmSoil = Mathf.Clamp01((0.36f - cloverPatch) * 2.5f) * 0.045f;
                    float lushGreen = Mathf.Clamp01((blades - 0.55f) * 2.2f) * 0.035f;

                    byte r = (byte)Mathf.Clamp(Mathf.RoundToInt((turf + warmSoil - lushGreen * 0.3f) * 255f), 0, 255);
                    byte g = (byte)Mathf.Clamp(Mathf.RoundToInt((turf + 0.025f + lushGreen) * 255f), 0, 255);
                    byte b = (byte)Mathf.Clamp(Mathf.RoundToInt((turf - warmSoil * 0.6f - 0.02f) * 255f), 0, 255);
                    pixels[y * w + x] = new Color32(r, g, b, 255);
                }
            }
        }

        private static void GenerateBirchBarkTexture(Color32[] pixels, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / w;
                    float baseNoise = PeriodicValueNoise(u, v, 10, 103);
                    float paperyGrain = PeriodicValueNoise(u * 0.6f, v * 4.5f, 28, 211);
                    float microNoise = PeriodicValueNoise(u, v, 72, 239);

                    // Fine horizontal lenticels + diamond bark fissures
                    float lenticelField = PeriodicValueNoise(u * 0.25f, v * 4.5f, 20, 307);
                    float fineLenticel = PeriodicValueNoise(u * 0.30f, v * 7.5f, 24, 331);
                    float band = Mathf.Clamp01((lenticelField - 0.66f) * 9.0f);
                    float thinBand = Mathf.Clamp01((fineLenticel - 0.72f) * 10.0f) * 0.55f;

                    float knotNoise = PeriodicValueNoise(u, v, 9, 409);
                    float darkSpot = Mathf.Clamp01((knotNoise - 0.77f) * 7.5f) * 0.75f;

                    float lum = 0.89f + (baseNoise - 0.5f) * 0.07f + (paperyGrain - 0.5f) * 0.06f + (microNoise - 0.5f) * 0.03f;
                    lum = Mathf.Lerp(lum, 0.21f, Mathf.Max(Mathf.Max(band * 0.82f, thinBand), darkSpot));

                    // Subtle moss/lichen tint near base of trunk
                    float baseMoss = (1f - SmoothStep(0.02f, 0.22f, v)) * Mathf.Clamp01((PeriodicValueNoise(u, v, 12, 431) - 0.35f) * 1.8f);
                    Color barkCol = new Color(lum * 0.985f, (lum - 0.015f) * 0.965f, (lum - 0.035f) * 0.920f, 1f);
                    Color mossCol = new Color(0.28f, 0.36f, 0.20f, 1f);
                    pixels[y * w + x] = (Color32)Color.Lerp(barkCol, mossCol, baseMoss * 0.60f);
                }
            }
        }

        private static void GeneratePineBarkTexture(Color32[] pixels, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / w;
                    // Deep vertical furrowed pine/oak bark with scaly ridges
                    float furrow = PeriodicValueNoise(u * 2.4f, v * 0.42f, 16, 503);
                    float plate = PeriodicValueNoise(u * 1.1f, v * 1.4f, 28, 607);
                    float grain = PeriodicValueNoise(u * 1.8f, v * 0.8f, 64, 709);
                    float fissure = Mathf.Clamp01((0.46f - furrow) * 3.8f);
                    float t = Mathf.Clamp01(furrow * 0.55f + plate * 0.30f + grain * 0.15f);

                    Color ridgeCol = Color.Lerp(new Color(0.26f, 0.18f, 0.13f), new Color(0.45f, 0.33f, 0.23f), t);
                    Color creviceCol = new Color(0.14f, 0.09f, 0.07f);
                    Color c = Color.Lerp(ridgeCol, creviceCol, fissure * 0.72f);
                    pixels[y * w + x] = (Color32)c;
                }
            }
        }

        private static void GenerateMossyRockTexture(Color32[] pixels, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / w;
                    float macro = PeriodicValueNoise(u, v, 8, 811);
                    float speckle = PeriodicValueNoise(u, v, 48, 827);
                    float fine = PeriodicValueNoise(u, v, 96, 853);
                    float mossPatch = PeriodicValueNoise(u, v, 14, 877);

                    float lum = 0.54f + (macro - 0.5f) * 0.20f + (speckle - 0.5f) * 0.14f + (fine - 0.5f) * 0.08f;
                    Color granite = new Color(lum, lum * 0.99f, lum * 0.96f, 1f);
                    Color lichen = new Color(0.40f, 0.48f, 0.32f, 1f);
                    float mossMask = Mathf.Clamp01((mossPatch - 0.60f) * 2.8f);
                    pixels[y * w + x] = (Color32)Color.Lerp(granite, lichen, mossMask * 0.55f);
                }
            }
        }

        private static void GenerateWeatheredWoodTexture(Color32[] pixels, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                float v = (float)y / h;
                for (int x = 0; x < w; x++)
                {
                    float u = (float)x / w;
                    float grain = PeriodicValueNoise(u * 0.35f, v * 3.8f, 24, 911);
                    float fineFiber = PeriodicValueNoise(u * 0.45f, v * 7.5f, 48, 929);
                    float ring = 0.5f + 0.5f * Mathf.Sin((v * 14f + grain * 4.5f) * Mathf.PI);
                    float t = Mathf.Clamp01(grain * 0.50f + fineFiber * 0.30f + ring * 0.20f);
                    Color c = Color.Lerp(new Color(0.32f, 0.24f, 0.17f), new Color(0.54f, 0.44f, 0.34f), t);
                    pixels[y * w + x] = (Color32)c;
                }
            }
        }

        private static void GenerateSoftGlowTexture(Color32[] pixels, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                float ny = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f) / w * 2f - 1f;
                    float r2 = nx * nx + ny * ny;
                    float alpha = r2 >= 1f ? 0f : Mathf.Exp(-r2 * 5.2f) * (1f - r2);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    pixels[y * w + x] = new Color32(255, 255, 255, a);
                }
            }
        }

        private static void GenerateHeartIconTexture(Color32[] pixels, int w, int h)
        {
            for (int y = 0; y < h; y++)
            {
                float ny = ((y + 0.5f) / h * 2f - 1f) * 1.32f + 0.12f;
                for (int x = 0; x < w; x++)
                {
                    float nx = ((x + 0.5f) / w * 2f - 1f) * 1.32f;
                    // Smooth implicit heart curve: (x^2 + y^2 - 1)^3 - x^2 * y^3 = 0
                    float x2 = nx * nx;
                    float y2 = ny * ny;
                    float a = x2 + y2 - 1f;
                    float f = a * a * a - x2 * (ny * y2);

                    float edgeAlpha = Mathf.Clamp01(0.5f - f * 7.5f);
                    float rimMask = Mathf.Clamp01(1f - Mathf.Abs(f) * 6.0f);
                    float softOuterShadow = Mathf.Exp(-Mathf.Max(0f, f) * 5.0f) * 0.22f * (1f - Mathf.Clamp01((x2 + y2) * 0.45f));
                    float highlight = 0.86f + 0.14f * Mathf.Clamp01(0.5f - (nx * 0.35f - ny * 0.45f));
                    // Subtle darker rim so heart silhouette stays crisp over bright sunny meadow
                    float rgbFactor = Mathf.Lerp(highlight, 0.52f, rimMask * 0.45f);
                    byte rgb = (byte)Mathf.Clamp(Mathf.RoundToInt(rgbFactor * 255f), 0, 255);
                    byte alpha = (byte)Mathf.Clamp(Mathf.RoundToInt(Mathf.Max(edgeAlpha, softOuterShadow) * 255f), 0, 255);
                    pixels[y * w + x] = new Color32(rgb, rgb, rgb, alpha);
                }
            }
        }

        private static float ComputeMeadowHeight(float u, float v)
        {
            float n1 = PeriodicValueNoise(u, v, 14, 17);
            float strandA = PeriodicValueNoise(u * 2.4f + v * 0.6f, v * 0.45f, 36, 47);
            float strandB = PeriodicValueNoise(u * 0.50f, v * 2.6f - u * 0.55f, 40, 61);
            float fine = PeriodicValueNoise(u, v, 96, 97);
            return n1 * 0.30f + Mathf.Max(strandA, strandB) * 0.48f + fine * 0.22f;
        }

        private static float ComputeBirchBarkHeight(float u, float v)
        {
            float basePapery = PeriodicValueNoise(u * 0.4f, v * 3.2f, 16, 109);
            float lenticelField = PeriodicValueNoise(u * 0.25f, v * 4.5f, 20, 307);
            float groove = Mathf.Clamp01((lenticelField - 0.66f) * 9.0f);
            return basePapery * 0.60f - groove * 0.50f + PeriodicValueNoise(u, v, 64, 223) * 0.18f;
        }

        private static float ComputePineBarkHeight(float u, float v)
        {
            float furrow = PeriodicValueNoise(u * 2.4f, v * 0.42f, 16, 503);
            float plate = PeriodicValueNoise(u * 1.1f, v * 1.4f, 28, 607);
            float fine = PeriodicValueNoise(u * 1.8f, v * 0.8f, 64, 719);
            return furrow * 0.62f + plate * 0.25f + fine * 0.13f;
        }

        private static float ComputeRockHeight(float u, float v)
        {
            float crag = PeriodicValueNoise(u, v, 8, 811);
            float grain = PeriodicValueNoise(u, v, 32, 827);
            float fine = PeriodicValueNoise(u, v, 84, 853);
            return crag * 0.52f + grain * 0.30f + fine * 0.18f;
        }

        private static float ComputeWeatheredWoodHeight(float u, float v)
        {
            float grain = PeriodicValueNoise(u * 0.35f, v * 3.8f, 24, 911);
            float fiber = PeriodicValueNoise(u * 0.45f, v * 7.5f, 48, 929);
            return grain * 0.62f + fiber * 0.38f;
        }

        private static void GenerateCloudClusterTexture(Color32[] pixels, int w, int h)
        {
            Vector3[] lobes =
            {
                new Vector3(0.00f,  0.02f, 0.52f),
                new Vector3(-0.28f, -0.06f, 0.38f),
                new Vector3(0.28f, -0.05f, 0.40f),
                new Vector3(-0.14f, 0.16f, 0.36f),
                new Vector3(0.16f,  0.14f, 0.34f),
                new Vector3(-0.42f, -0.14f, 0.26f),
                new Vector3(0.42f, -0.12f, 0.26f)
            };

            for (int y = 0; y < h; y++)
            {
                float ny = (y + 0.5f) / h * 2f - 1f;
                for (int x = 0; x < w; x++)
                {
                    float nx = (x + 0.5f) / w * 2f - 1f;
                    float density = 0f;
                    for (int i = 0; i < lobes.Length; i++)
                    {
                        float dx = (nx - lobes[i].x) / lobes[i].z;
                        float dy = (ny - lobes[i].y) / (lobes[i].z * 0.72f);
                        float d2 = dx * dx + dy * dy;
                        if (d2 < 1f)
                        {
                            float wgt = (1f - d2) * (1f - d2);
                            density = Mathf.Max(density, wgt);
                        }
                    }
                    float noise = PeriodicValueNoise((float)x / w, (float)y / h, 8, 907);
                    float alpha = Mathf.Clamp01(density * (0.78f + 0.35f * noise));
                    float shade = Mathf.Lerp(0.90f, 1.0f, Mathf.Clamp01(ny * 0.5f + 0.5f));
                    byte c = (byte)Mathf.Clamp(Mathf.RoundToInt(shade * 255f), 0, 255);
                    byte a = (byte)Mathf.Clamp(Mathf.RoundToInt(alpha * 255f), 0, 255);
                    pixels[y * w + x] = new Color32(c, c, c, a);
                }
            }
        }

        private static void GenerateBirchLeafSprigTexture(Color32[] pixels, int w, int h)
        {
            // Pre-fill transparent pixels with leaf green to prevent dark mipmap borders on cutout edges
            Color32 clearBase = new Color32(104, 152, 52, 0);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = clearBase;

            Color32 twigCol = new Color32(98, 84, 62, 255);
            DrawTwigSegment(pixels, w, h, new Vector2(0.50f, 0.04f), new Vector2(0.50f, 0.84f), 0.014f, 0.005f, twigCol);

            Vector2[] branchStarts =
            {
                new Vector2(0.50f, 0.18f), new Vector2(0.50f, 0.30f),
                new Vector2(0.50f, 0.44f), new Vector2(0.50f, 0.56f),
                new Vector2(0.50f, 0.68f), new Vector2(0.50f, 0.78f)
            };
            Vector2[] branchEnds =
            {
                new Vector2(0.22f, 0.34f), new Vector2(0.79f, 0.46f),
                new Vector2(0.18f, 0.62f), new Vector2(0.82f, 0.70f),
                new Vector2(0.28f, 0.84f), new Vector2(0.70f, 0.90f)
            };
            for (int b = 0; b < branchStarts.Length; b++)
            {
                DrawTwigSegment(pixels, w, h, branchStarts[b], branchEnds[b], 0.008f, 0.003f, twigCol);
            }

            System.Random rng = new System.Random(1901);
            for (int b = 0; b < branchStarts.Length; b++)
            {
                int leavesOnBranch = 5;
                for (int l = 0; l < leavesOnBranch; l++)
                {
                    float t = Mathf.Lerp(0.22f, 1.0f, (float)l / (leavesOnBranch - 1));
                    Vector2 origin = Vector2.Lerp(branchStarts[b], branchEnds[b], t);
                    Vector2 dir = (branchEnds[b] - branchStarts[b]).normalized;
                    float side = (l % 2 == 0) ? 1f : -1f;
                    Vector2 leafDir = (dir * 0.7f + new Vector2(-dir.y, dir.x) * side * 0.75f).normalized;
                    float len = 0.135f + (float)rng.NextDouble() * 0.045f;
                    float wid = len * 0.74f;
                    Color baseCol = Color.Lerp(new Color(0.40f, 0.64f, 0.19f), new Color(0.64f, 0.82f, 0.29f), (float)rng.NextDouble());
                    DrawBotanicalLeaf(pixels, w, h, origin, leafDir, len, wid, serrationAmp: 0.08f, baseCol);
                }
            }
            // Apical & central fill leaves
            DrawBotanicalLeaf(pixels, w, h, new Vector2(0.50f, 0.82f), new Vector2(0.04f, 0.99f).normalized, 0.155f, 0.110f, 0.08f, new Color(0.58f, 0.78f, 0.26f));
            DrawBotanicalLeaf(pixels, w, h, new Vector2(0.47f, 0.76f), new Vector2(-0.45f, 0.89f).normalized, 0.145f, 0.100f, 0.08f, new Color(0.50f, 0.72f, 0.23f));
            DrawBotanicalLeaf(pixels, w, h, new Vector2(0.53f, 0.76f), new Vector2(0.48f, 0.88f).normalized, 0.145f, 0.100f, 0.08f, new Color(0.54f, 0.75f, 0.24f));
            DrawBotanicalLeaf(pixels, w, h, new Vector2(0.50f, 0.50f), new Vector2(-0.18f, 0.98f).normalized, 0.13f, 0.095f, 0.08f, new Color(0.46f, 0.69f, 0.21f));
            DrawBotanicalLeaf(pixels, w, h, new Vector2(0.50f, 0.36f), new Vector2(0.22f, 0.97f).normalized, 0.13f, 0.095f, 0.08f, new Color(0.44f, 0.67f, 0.20f));
        }

        private static void GenerateOakLeafSprigTexture(Color32[] pixels, int w, int h)
        {
            Color32 clearBase = new Color32(78, 128, 38, 0);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = clearBase;

            Color32 twigCol = new Color32(82, 62, 42, 255);
            DrawTwigSegment(pixels, w, h, new Vector2(0.50f, 0.04f), new Vector2(0.50f, 0.82f), 0.018f, 0.007f, twigCol);

            Vector2[] starts =
            {
                new Vector2(0.50f, 0.22f), new Vector2(0.50f, 0.34f),
                new Vector2(0.50f, 0.48f), new Vector2(0.50f, 0.60f),
                new Vector2(0.50f, 0.72f)
            };
            Vector2[] ends =
            {
                new Vector2(0.20f, 0.38f), new Vector2(0.80f, 0.48f),
                new Vector2(0.16f, 0.64f), new Vector2(0.84f, 0.72f),
                new Vector2(0.32f, 0.86f)
            };
            for (int b = 0; b < starts.Length; b++)
            {
                DrawTwigSegment(pixels, w, h, starts[b], ends[b], 0.011f, 0.004f, twigCol);
            }

            System.Random rng = new System.Random(2025);
            for (int b = 0; b < starts.Length; b++)
            {
                for (int l = 0; l < 5; l++)
                {
                    float t = Mathf.Lerp(0.24f, 1.0f, (float)l / 4f);
                    Vector2 origin = Vector2.Lerp(starts[b], ends[b], t);
                    Vector2 dir = (ends[b] - starts[b]).normalized;
                    float side = (l % 2 == 0) ? 1f : -1f;
                    Vector2 leafDir = (dir * 0.65f + new Vector2(-dir.y, dir.x) * side * 0.78f).normalized;
                    float len = 0.165f + (float)rng.NextDouble() * 0.05f;
                    float wid = len * 0.64f;
                    Color baseCol = Color.Lerp(new Color(0.24f, 0.48f, 0.15f), new Color(0.48f, 0.70f, 0.24f), (float)rng.NextDouble());
                    DrawBotanicalLeaf(pixels, w, h, origin, leafDir, len, wid, serrationAmp: 0.14f, baseCol);
                }
            }
            DrawBotanicalLeaf(pixels, w, h, new Vector2(0.50f, 0.80f), new Vector2(0f, 1f), 0.18f, 0.115f, 0.14f, new Color(0.42f, 0.65f, 0.21f));
            DrawBotanicalLeaf(pixels, w, h, new Vector2(0.56f, 0.76f), new Vector2(0.55f, 0.84f).normalized, 0.165f, 0.105f, 0.14f, new Color(0.36f, 0.59f, 0.19f));
            DrawBotanicalLeaf(pixels, w, h, new Vector2(0.50f, 0.46f), new Vector2(0.15f, 0.99f).normalized, 0.155f, 0.10f, 0.14f, new Color(0.30f, 0.54f, 0.17f));
        }

        private static void GeneratePineNeedleBoughTexture(Color32[] pixels, int w, int h)
        {
            Color32 clearBase = new Color32(46, 90, 42, 0);
            for (int i = 0; i < pixels.Length; i++) pixels[i] = clearBase;

            Color32 woodyStem = new Color32(96, 66, 44, 255);
            // Main shoot + 4 lateral woody shoots
            DrawTwigSegment(pixels, w, h, new Vector2(0.50f, 0.03f), new Vector2(0.50f, 0.88f), 0.018f, 0.006f, woodyStem);
            Vector2[] subStarts =
            {
                new Vector2(0.50f, 0.22f), new Vector2(0.50f, 0.28f),
                new Vector2(0.50f, 0.48f), new Vector2(0.50f, 0.54f)
            };
            Vector2[] subEnds =
            {
                new Vector2(0.22f, 0.54f), new Vector2(0.78f, 0.58f),
                new Vector2(0.25f, 0.78f), new Vector2(0.75f, 0.80f)
            };
            for (int i = 0; i < subStarts.Length; i++)
            {
                DrawTwigSegment(pixels, w, h, subStarts[i], subEnds[i], 0.011f, 0.004f, woodyStem);
            }

            System.Random rng = new System.Random(3031);
            // Radiating conifer needles along main and lateral twigs
            for (int i = 0; i < 65; i++)
            {
                float t = Mathf.Lerp(0.14f, 0.96f, (float)i / 64f);
                Vector2 root = new Vector2(0.50f, Mathf.Lerp(0.06f, 0.88f, t));
                float side = (i % 2 == 0) ? -1f : 1f;
                float spread = Mathf.Lerp(0.85f, 0.35f, t) + (float)(rng.NextDouble() * 0.2 - 0.1);
                Vector2 dir = new Vector2(side * spread, 0.82f + (float)rng.NextDouble() * 0.25f).normalized;
                float len = Mathf.Lerp(0.17f, 0.11f, t) + (float)rng.NextDouble() * 0.04f;
                Color col = Color.Lerp(new Color(0.15f, 0.35f, 0.16f), new Color(0.32f, 0.56f, 0.24f), (float)rng.NextDouble());
                DrawPineNeedle(pixels, w, h, root, dir, len, 0.0085f, col);
            }

            for (int b = 0; b < subStarts.Length; b++)
            {
                Vector2 bDir = (subEnds[b] - subStarts[b]).normalized;
                Vector2 bPerp = new Vector2(-bDir.y, bDir.x);
                for (int i = 0; i < 26; i++)
                {
                    float t = Mathf.Lerp(0.15f, 1.0f, (float)i / 25f);
                    Vector2 root = Vector2.Lerp(subStarts[b], subEnds[b], t);
                    float side = (i % 2 == 0) ? -1f : 1f;
                    Vector2 dir = (bDir * 0.8f + bPerp * side * (0.48f + (float)rng.NextDouble() * 0.2f)).normalized;
                    float len = 0.12f + (float)rng.NextDouble() * 0.04f;
                    Color col = Color.Lerp(new Color(0.17f, 0.38f, 0.17f), new Color(0.35f, 0.58f, 0.25f), t * 0.65f + (float)rng.NextDouble() * 0.35f);
                    DrawPineNeedle(pixels, w, h, root, dir, len, 0.008f, col);
                }
            }
        }

        private static void DrawTwigSegment(Color32[] pixels, int w, int h, Vector2 p0, Vector2 p1, float r0, float r1, Color32 col)
        {
            Vector2 d = p1 - p0;
            float len = d.magnitude;
            if (len < 1e-5f) return;
            Vector2 dir = d / len;
            float pad = Mathf.Max(r0, r1) + 0.01f;
            int minX = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(p0.x, p1.x) - pad) * w));
            int maxX = Mathf.Min(w - 1, Mathf.CeilToInt((Mathf.Max(p0.x, p1.x) + pad) * w));
            int minY = Mathf.Max(0, Mathf.FloorToInt((Mathf.Min(p0.y, p1.y) - pad) * h));
            int maxY = Mathf.Min(h - 1, Mathf.CeilToInt((Mathf.Max(p0.y, p1.y) + pad) * h));

            for (int y = minY; y <= maxY; y++)
            {
                float py = (y + 0.5f) / h;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = (x + 0.5f) / w;
                    Vector2 v = new Vector2(px, py) - p0;
                    float proj = Mathf.Clamp(Vector2.Dot(v, dir), 0f, len);
                    float t = proj / len;
                    float dist = (v - dir * proj).magnitude;
                    float r = Mathf.Lerp(r0, r1, t);
                    if (dist <= r)
                    {
                        pixels[y * w + x] = col;
                    }
                }
            }
        }

        private static void DrawBotanicalLeaf(
            Color32[] pixels,
            int w,
            int h,
            Vector2 origin,
            Vector2 dir,
            float length,
            float halfWidth,
            float serrationAmp,
            Color baseColor)
        {
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float bound = length + halfWidth + 0.02f;
            int minX = Mathf.Max(0, Mathf.FloorToInt((origin.x - bound) * w));
            int maxX = Mathf.Min(w - 1, Mathf.CeilToInt((origin.x + bound) * w));
            int minY = Mathf.Max(0, Mathf.FloorToInt((origin.y - bound) * h));
            int maxY = Mathf.Min(h - 1, Mathf.CeilToInt((origin.y + bound) * h));

            for (int y = minY; y <= maxY; y++)
            {
                float py = (y + 0.5f) / h;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = (x + 0.5f) / w;
                    Vector2 v = new Vector2(px, py) - origin;
                    float along = Vector2.Dot(v, dir) / length;
                    if (along < 0f || along > 1f) continue;

                    float across = Vector2.Dot(v, perp) / (halfWidth * 0.5f);
                    float profile = Mathf.Sin(along * Mathf.PI) * Mathf.Pow(1f - along * 0.45f, 0.45f);
                    float serration = 1f + serrationAmp * Mathf.Sin(along * Mathf.PI * 10f);
                    float maxAcross = profile * serration;
                    float absAcross = Mathf.Abs(across);
                    if (absAcross <= maxAcross)
                    {
                        float vein = Mathf.Exp(-absAcross * absAcross * 18f) * 0.14f;
                        float edgeShade = Mathf.Lerp(1.06f, 0.84f, absAcross / Mathf.Max(0.01f, maxAcross));
                        Color c = baseColor * edgeShade + new Color(vein * 0.6f, vein * 0.9f, vein * 0.2f, 0f);
                        c.a = 1f;
                        pixels[y * w + x] = (Color32)c;
                    }
                }
            }
        }

        private static void DrawPineNeedle(
            Color32[] pixels,
            int w,
            int h,
            Vector2 root,
            Vector2 dir,
            float length,
            float halfWidth,
            Color baseColor)
        {
            Vector2 perp = new Vector2(-dir.y, dir.x);
            float bound = length + halfWidth + 0.01f;
            int minX = Mathf.Max(0, Mathf.FloorToInt((root.x - bound) * w));
            int maxX = Mathf.Min(w - 1, Mathf.CeilToInt((root.x + bound) * w));
            int minY = Mathf.Max(0, Mathf.FloorToInt((root.y - bound) * h));
            int maxY = Mathf.Min(h - 1, Mathf.CeilToInt((root.y + bound) * h));

            for (int y = minY; y <= maxY; y++)
            {
                float py = (y + 0.5f) / h;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = (x + 0.5f) / w;
                    Vector2 v = new Vector2(px, py) - root;
                    float along = Vector2.Dot(v, dir) / length;
                    if (along < 0f || along > 1f) continue;

                    float dist = Mathf.Abs(Vector2.Dot(v, perp));
                    float maxR = halfWidth * (1f - along * 0.85f);
                    if (dist <= maxR)
                    {
                        Color c = Color.Lerp(baseColor * 0.88f, baseColor * 1.12f, along);
                        c.a = 1f;
                        pixels[y * w + x] = (Color32)c;
                    }
                }
            }
        }

        // =====================================================================
        // Material Helpers
        // =====================================================================
        private static Material CreateOrUpdateMaterial(string filename, string shaderName, Action<Material> configure)
        {
            string path = $"{MatDir}/{filename}";
            Shader shader = Shader.Find(shaderName);
            if (shader == null)
            {
                Debug.LogWarning($"[ForestClearingBuilder] Shader '{shaderName}' not found, falling back to Standard.");
                shader = Shader.Find("Standard");
            }

            Material mat = AssetDatabase.LoadAssetAtPath<Material>(path);
            if (mat == null)
            {
                mat = new Material(shader);
                configure(mat);
                AssetDatabase.CreateAsset(mat, path);
            }
            else
            {
                mat.shader = shader;
                configure(mat);
                EditorUtility.SetDirty(mat);
            }
            return mat;
        }

        private static void ConfigureTransparentParticleMaterial(Material m, Texture2D tex, Color color, bool additive)
        {
            m.SetTexture("_MainTex", tex);
            m.SetColor("_Color", color);
            m.SetFloat("_Mode", additive ? 4f : 2f);
            m.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            m.SetInt("_DstBlend", additive ? (int)BlendMode.One : (int)BlendMode.OneMinusSrcAlpha);
            m.SetInt("_ZWrite", 0);
            m.DisableKeyword("_ALPHATEST_ON");
            m.EnableKeyword("_ALPHABLEND_ON");
            m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
            m.renderQueue = 3000;
        }

        private static Mesh SaveMeshAsset(string filename, Mesh mesh)
        {
            string path = $"{MeshDir}/{filename}";
            Mesh existing = AssetDatabase.LoadAssetAtPath<Mesh>(path);
            if (existing != null)
            {
                EditorUtility.CopySerialized(mesh, existing);
                UnityEngine.Object.DestroyImmediate(mesh);
                EditorUtility.SetDirty(existing);
                return existing;
            }
            AssetDatabase.CreateAsset(mesh, path);
            return mesh;
        }

        // =====================================================================
        // Procedural Geometry Generators
        // =====================================================================
        private static Mesh BuildGroundMesh()
        {
            const int res = 96;
            const float size = 180f;
            float half = size * 0.5f;
            MeshBuilder mb = MeshBuilder.Create();

            Color sunlitMeadow = new Color(0.28f, 0.45f, 0.17f, 1f);
            Color goldenMeadow = new Color(0.36f, 0.52f, 0.20f, 1f);
            Color warmClearing = new Color(0.38f, 0.44f, 0.23f, 1f);
            Color forestMoss = new Color(0.16f, 0.25f, 0.12f, 1f);

            for (int zIdx = 0; zIdx <= res; zIdx++)
            {
                float tz = (float)zIdx / res;
                float z = -half + tz * size;
                for (int xIdx = 0; xIdx <= res; xIdx++)
                {
                    float tx = (float)xIdx / res;
                    float x = -half + tx * size;
                    float y = SampleGroundHeight(x, z);
                    float r = Mathf.Sqrt(x * x + z * z);

                    float patch = 0.5f + 0.5f * Mathf.Sin(x * 0.16f + 0.4f) * Mathf.Cos(z * 0.14f - 0.7f);
                    float finePatch = 0.5f + 0.5f * Mathf.Sin(x * 0.42f - 0.9f) * Mathf.Cos(z * 0.38f + 0.5f);
                    Color meadow = Color.Lerp(sunlitMeadow, goldenMeadow, patch * 0.70f + finePatch * 0.25f);

                    float centerMask = 1f - SmoothStep(1.2f, 4.4f, r);
                    meadow = Color.Lerp(meadow, warmClearing, centerMask * 0.26f);

                    float forestMask = SmoothStep(13.5f, 32.0f, r);
                    Color finalCol = Color.Lerp(meadow, forestMoss, forestMask);

                    mb.Verts.Add(new Vector3(x, y, z));
                    mb.UVs.Add(new Vector2(tx, tz));
                    mb.Colors.Add(finalCol);
                }
            }

            int stride = res + 1;
            for (int z = 0; z < res; z++)
            {
                for (int x = 0; x < res; x++)
                {
                    int i0 = z * stride + x;
                    int i1 = i0 + 1;
                    int i2 = i0 + stride;
                    int i3 = i2 + 1;

                    mb.Tris.Add(i0); mb.Tris.Add(i2); mb.Tris.Add(i1);
                    mb.Tris.Add(i1); mb.Tris.Add(i2); mb.Tris.Add(i3);
                }
            }

            return mb.ToMesh("ClearingGround", recalculateNormals: true);
        }

        private static Mesh BuildPineTrunkMesh(bool farLod = false)
        {
            MeshBuilder mb = MeshBuilder.Create();
            AddTaperedTube(
                mb,
                new Vector3(0f, -0.15f, 0f),
                new Vector3(0.05f, 7.2f, -0.03f),
                0.28f,
                0.04f,
                farLod ? 5 : 7,
                farLod ? 3 : 5,
                0.18f,
                Color.white,
                t => Vector3.right * Mathf.Sin(t * Mathf.PI) * 0.08f
            );
            return mb.ToMesh(farLod ? "PineTree_Far_Trunk" : "PineTree_Trunk", recalculateNormals: true);
        }

        private static Mesh BuildPineFoliageMesh(System.Random rng, bool farLod = false)
        {
            MeshBuilder mb = MeshBuilder.Create();
            Vector3 canopyCenter = new Vector3(0f, 4.6f, 0f);
            Color innerGreen = new Color(0.56f, 0.62f, 0.54f, 1f);
            Color outerGreen = new Color(0.96f, 1.00f, 0.90f, 1f);

            int tiers = farLod ? 4 : 6;
            for (int tier = 0; tier < tiers; tier++)
            {
                float t = (float)tier / (tiers - 1);
                float baseY = Mathf.Lerp(2.1f, 6.2f, t);
                float radius = Mathf.Lerp(2.45f, 0.85f, t);
                int boughs = Mathf.RoundToInt(Mathf.Lerp(farLod ? 6f : 9f, farLod ? 4f : 5f, t));
                float angleOff = tier * 0.55f;

                for (int b = 0; b < boughs; b++)
                {
                    float yaw = angleOff + ((float)b / boughs) * Mathf.PI * 2f + (float)(rng.NextDouble() * 0.25 - 0.125);
                    float droop = Mathf.Lerp(26f, 14f, t) + (float)(rng.NextDouble() * 8f - 4f);
                    float roll = (float)(rng.NextDouble() * 32f - 16f);
                    float len = radius * (farLod ? 1.12f : 0.95f + (float)rng.NextDouble() * 0.22f);
                    float wid = len * (farLod ? 1.02f : 0.85f);
                    Vector3 stemPos = new Vector3(Mathf.Sin(yaw) * 0.12f, baseY + (float)(rng.NextDouble() * 0.25 - 0.125), Mathf.Cos(yaw) * 0.12f);
                    Quaternion rot = Quaternion.Euler(90f - droop, yaw * Mathf.Rad2Deg, roll);
                    AddCurvedFoliageCard(mb, stemPos, rot, wid, len, arch: len * 0.16f, canopyCenter, innerGreen, outerGreen);

                    if (!farLod)
                    {
                        // Secondary slightly pitched card to give true 3D thickness from side & upward angles
                        Quaternion crossRot = Quaternion.Euler(90f - droop + 14f, yaw * Mathf.Rad2Deg + 18f, roll + 54f);
                        AddCurvedFoliageCard(mb, stemPos, crossRot, wid * 0.85f, len * 0.9f, arch: len * 0.12f, canopyCenter, innerGreen, outerGreen);
                    }
                }
            }

            // Conifer spire crown
            int spireCount = farLod ? 3 : 5;
            for (int s = 0; s < spireCount; s++)
            {
                float yaw = (s / (float)spireCount) * 360f;
                Quaternion rot = Quaternion.Euler(22f, yaw, (float)(rng.NextDouble() * 20f - 10f));
                AddCurvedFoliageCard(mb, new Vector3(0f, 6.6f, 0f), rot, farLod ? 1.15f : 0.95f, 1.85f, 0.14f, canopyCenter, innerGreen, outerGreen);
            }

            return mb.ToMesh(farLod ? "PineTree_Far_Foliage" : "PineTree_Foliage", recalculateNormals: false);
        }

        private static Mesh BuildBirchTrunkMesh(bool farLod = false)
        {
            MeshBuilder mb = MeshBuilder.Create();
            // Main gently S-curved birch trunk
            AddTaperedTube(
                mb,
                new Vector3(0f, -0.15f, 0f),
                new Vector3(0.18f, 7.6f, 0.08f),
                0.20f,
                0.04f,
                farLod ? 5 : 7,
                farLod ? 4 : 6,
                0.15f,
                Color.white,
                t => new Vector3(Mathf.Sin(t * Mathf.PI * 1.4f) * 0.14f, 0f, Mathf.Cos(t * Mathf.PI) * 0.08f)
            );
            if (!farLod)
            {
                // 3 forked upper limbs
                AddTaperedTube(mb, new Vector3(0.08f, 3.9f, 0.02f), new Vector3(-0.95f, 6.2f, 0.55f), 0.075f, 0.022f, 5, 3, 0f, Color.white, null);
                AddTaperedTube(mb, new Vector3(0.10f, 4.5f, 0.05f), new Vector3(1.05f, 6.7f, -0.45f), 0.070f, 0.020f, 5, 3, 0f, Color.white, null);
                AddTaperedTube(mb, new Vector3(0.12f, 5.1f, 0.04f), new Vector3(-0.35f, 7.3f, -0.90f), 0.060f, 0.018f, 5, 3, 0f, Color.white, null);
            }
            return mb.ToMesh(farLod ? "BirchTree_Far_Trunk" : "BirchTree_Trunk", recalculateNormals: true);
        }

        private static Mesh BuildBirchFoliageMesh(System.Random rng, bool farLod = false)
        {
            MeshBuilder mb = MeshBuilder.Create();
            Vector3 canopyCenter = new Vector3(0f, 6.5f, 0f);
            Vector3[] centers =
            {
                new Vector3(0.15f, 7.2f, 0.05f),
                new Vector3(-0.95f, 5.9f, 0.55f),
                new Vector3(1.05f, 6.3f, -0.45f),
                new Vector3(-0.35f, 6.9f, -0.90f),
                new Vector3(0.60f, 7.0f, 0.65f),
                new Vector3(-0.70f, 5.2f, -0.25f),
                new Vector3(0.65f, 5.4f, 0.48f),
                new Vector3(-0.15f, 6.1f, 0.88f),
                new Vector3(0.10f, 7.8f, -0.18f),
                new Vector3(-0.55f, 6.7f, 0.15f)
            };
            Color shadeCol = new Color(0.62f, 0.72f, 0.50f, 1f);
            Color sunlitCol = new Color(0.98f, 1.00f, 0.88f, 1f);

            int cardsPerCluster = farLod ? 1 : 3;
            float sizeBoost = farLod ? 1.28f : 1.0f;
            int step = farLod ? 1 : 1;
            for (int ci = 0; ci < centers.Length; ci += step)
            {
                Vector3 c = centers[ci];
                for (int k = 0; k < cardsPerCluster; k++)
                {
                    float yaw = (float)(rng.NextDouble() * 360.0);
                    float pitch = (float)(rng.NextDouble() * 55.0 - 15.0);
                    float roll = (float)(rng.NextDouble() * 70.0 - 35.0);
                    float size = (1.65f + (float)rng.NextDouble() * 0.55f) * sizeBoost;
                    Vector3 offset = new Vector3(
                        (float)(rng.NextDouble() - 0.5) * 0.45f,
                        (float)(rng.NextDouble() - 0.5) * 0.35f,
                        (float)(rng.NextDouble() - 0.5) * 0.45f
                    );
                    AddCurvedFoliageCard(mb, c + offset - Vector3.up * (size * 0.35f), Quaternion.Euler(pitch, yaw, roll), size, size * 1.12f, size * 0.18f, canopyCenter, shadeCol, sunlitCol);
                }
            }
            return mb.ToMesh(farLod ? "BirchTree_Far_Foliage" : "BirchTree_Foliage", recalculateNormals: false);
        }

        private static Mesh BuildBroadleafTrunkMesh(bool farLod = false)
        {
            MeshBuilder mb = MeshBuilder.Create();
            AddTaperedTube(
                mb,
                new Vector3(0f, -0.2f, 0f),
                new Vector3(0f, 5.3f, 0f),
                0.36f,
                0.11f,
                farLod ? 5 : 8,
                farLod ? 3 : 5,
                0.28f,
                Color.white,
                t => new Vector3(Mathf.Sin(t * 2.5f) * 0.08f, 0f, 0f)
            );
            if (!farLod)
            {
                AddTaperedTube(mb, new Vector3(0f, 3.6f, 0f), new Vector3(-1.55f, 5.6f, 0.9f), 0.14f, 0.04f, 5, 3, 0f, Color.white, null);
                AddTaperedTube(mb, new Vector3(0f, 3.9f, 0f), new Vector3(1.50f, 5.8f, 0.7f), 0.14f, 0.04f, 5, 3, 0f, Color.white, null);
                AddTaperedTube(mb, new Vector3(0f, 4.1f, 0f), new Vector3(-0.7f, 6.0f, -1.45f), 0.13f, 0.04f, 5, 3, 0f, Color.white, null);
                AddTaperedTube(mb, new Vector3(0f, 4.3f, 0f), new Vector3(0.9f, 6.2f, -1.2f), 0.12f, 0.04f, 5, 3, 0f, Color.white, null);
            }
            return mb.ToMesh(farLod ? "BroadleafTree_Far_Trunk" : "BroadleafTree_Trunk", recalculateNormals: true);
        }

        private static Mesh BuildBroadleafFoliageMesh(System.Random rng, bool farLod = false)
        {
            MeshBuilder mb = MeshBuilder.Create();
            Vector3 canopyCenter = new Vector3(0f, 6.2f, 0f);
            Vector3[] centers =
            {
                new Vector3(0.0f, 6.2f, 0.0f),
                new Vector3(-1.45f, 5.4f, 0.85f),
                new Vector3(1.40f, 5.6f, 0.65f),
                new Vector3(-0.70f, 5.8f, -1.35f),
                new Vector3(0.85f, 5.9f, -1.15f),
                new Vector3(-1.25f, 6.6f, -0.35f),
                new Vector3(1.20f, 6.7f, -0.25f),
                new Vector3(0.0f, 5.3f, 1.40f),
                new Vector3(-0.45f, 7.4f, 0.42f),
                new Vector3(0.60f, 7.5f, -0.35f),
                new Vector3(-0.12f, 7.9f, 0.0f),
                new Vector3(0.15f, 4.9f, -1.40f)
            };
            Color shadowGreen = new Color(0.54f, 0.64f, 0.46f, 1f);
            Color sunlitGreen = new Color(0.95f, 0.99f, 0.84f, 1f);

            int cardsPerCluster = farLod ? 1 : 3;
            float sizeBoost = farLod ? 1.26f : 1.0f;
            foreach (Vector3 c in centers)
            {
                for (int k = 0; k < cardsPerCluster; k++)
                {
                    float yaw = (float)(rng.NextDouble() * 360.0);
                    float pitch = (float)(rng.NextDouble() * 60.0 - 15.0);
                    float roll = (float)(rng.NextDouble() * 80.0 - 40.0);
                    float size = (2.05f + (float)rng.NextDouble() * 0.65f) * sizeBoost;
                    Vector3 offset = new Vector3(
                        (float)(rng.NextDouble() - 0.5) * 0.55f,
                        (float)(rng.NextDouble() - 0.5) * 0.40f,
                        (float)(rng.NextDouble() - 0.5) * 0.55f
                    );
                    AddCurvedFoliageCard(mb, c + offset - Vector3.up * (size * 0.35f), Quaternion.Euler(pitch, yaw, roll), size, size * 1.15f, size * 0.22f, canopyCenter, shadowGreen, sunlitGreen);
                }
            }
            return mb.ToMesh(farLod ? "BroadleafTree_Far_Foliage" : "BroadleafTree_Foliage", recalculateNormals: false);
        }

        private static void AddCurvedFoliageCard(
            MeshBuilder mb,
            Vector3 stemOrigin,
            Quaternion rot,
            float width,
            float length,
            float arch,
            Vector3 canopyCenter,
            Color innerColor,
            Color outerColor)
        {
            int baseVert = mb.Verts.Count;
            float hw = width * 0.5f;

            // 3x2 gently arched quad (stem at v=0 -> outer leaf tips at v=1)
            float[] vRows = { 0.0f, 0.5f, 1.0f };
            float[] archOffsets = { 0.0f, arch, -arch * 0.25f };
            float[] widthScale = { 0.85f, 1.0f, 0.92f };

            for (int r = 0; r < 3; r++)
            {
                float vt = vRows[r];
                float y = length * vt;
                float z = archOffsets[r];
                float w = hw * widthScale[r];
                for (int c = 0; c < 2; c++)
                {
                    float ut = c;
                    float x = Mathf.Lerp(-w, w, ut);
                    Vector3 worldLocal = stemOrigin + rot * new Vector3(x, y, z);
                    Vector3 sphereNorm = (worldLocal - canopyCenter).normalized;
                    Vector3 smoothNorm = Vector3.Lerp(sphereNorm, Vector3.up, 0.26f).normalized;
                    float sunBlend = Mathf.Clamp01(0.35f + sphereNorm.y * 0.45f + vt * 0.30f);
                    Color col = Color.Lerp(innerColor, outerColor, sunBlend);
                    col.a = Mathf.Lerp(0.15f, 0.95f, vt);

                    mb.Verts.Add(worldLocal);
                    mb.Normals.Add(smoothNorm);
                    mb.UVs.Add(new Vector2(ut, vt));
                    mb.Colors.Add(col);
                }
            }

            for (int r = 0; r < 2; r++)
            {
                int i = baseVert + r * 2;
                mb.Tris.Add(i); mb.Tris.Add(i + 2); mb.Tris.Add(i + 1);
                mb.Tris.Add(i + 1); mb.Tris.Add(i + 2); mb.Tris.Add(i + 3);
            }
        }

        private static Mesh BuildMossyRockMesh(string meshName, int seed, float sx, float sy, float sz)
        {
            MeshBuilder mb = MeshBuilder.Create();
            System.Random rng = new System.Random(seed);
            Color rockGranite = new Color(0.49f, 0.48f, 0.45f, 1f);
            Color mossGreen = new Color(0.35f, 0.52f, 0.24f, 1f);

            AddPerturbedIcosphere(mb, new Vector3(0f, sy * 0.28f, 0f), new Vector3(sx, sy, sz), 2, 0.26f, rng, (pos, norm) =>
            {
                float mossMask = SmoothStep(0.38f, 0.85f, norm.y);
                return Color.Lerp(rockGranite, mossGreen, mossMask * 0.85f);
            });

            // Flatten base so rock embeds cleanly in soil
            for (int i = 0; i < mb.Verts.Count; i++)
            {
                Vector3 v = mb.Verts[i];
                if (v.y < -0.05f) v.y = -0.05f + (v.y + 0.05f) * 0.25f;
                mb.Verts[i] = v;
            }
            return mb.ToMesh(meshName, recalculateNormals: true);
        }

        private static Mesh BuildBushMesh(System.Random rng)
        {
            MeshBuilder mb = MeshBuilder.Create();
            Color darkShrub = new Color(0.24f, 0.44f, 0.18f);
            Color brightShrub = new Color(0.48f, 0.68f, 0.26f);

            Vector3[] lobes =
            {
                new Vector3(0f, 0.42f, 0f),
                new Vector3(-0.38f, 0.32f, 0.22f),
                new Vector3(0.40f, 0.34f, 0.16f),
                new Vector3(0.10f, 0.35f, -0.36f),
                new Vector3(-0.18f, 0.52f, -0.14f)
            };
            foreach (Vector3 c in lobes)
            {
                float r = 0.42f + (float)rng.NextDouble() * 0.14f;
                AddPerturbedIcosphere(mb, c, new Vector3(r * 1.15f, r * 0.9f, r * 1.15f), 1, 0.22f, rng, (pos, norm) =>
                {
                    float f = Mathf.Clamp01(0.35f + norm.y * 0.45f + pos.y * 0.3f);
                    Color col = Color.Lerp(darkShrub, brightShrub, f);
                    col.a = Mathf.Clamp01(pos.y * 1.2f);
                    return col;
                });
            }
            return mb.ToMesh("ForestBush", recalculateNormals: true);
        }

        private static Mesh BuildFernClusterMesh(System.Random rng)
        {
            MeshBuilder mb = MeshBuilder.Create();
            Color baseCol = new Color(0.24f, 0.45f, 0.18f, 0.0f);
            Color tipCol = new Color(0.52f, 0.74f, 0.28f, 0.85f);

            int fronds = 7;
            for (int f = 0; f < fronds; f++)
            {
                float angle = ((float)f / fronds) * Mathf.PI * 2f + (float)(rng.NextDouble() * 0.3);
                float len = 0.65f + (float)rng.NextDouble() * 0.28f;
                float arch = 0.32f + (float)rng.NextDouble() * 0.12f;
                Quaternion rot = Quaternion.Euler(0f, angle * Mathf.Rad2Deg, 0f);
                AddArchedBlade(mb, Vector3.zero, rot, 0.16f, len, arch, 4, baseCol, tipCol);
            }
            return mb.ToMesh("FernCluster", recalculateNormals: true);
        }

        private static Mesh BuildFallenLogMesh()
        {
            MeshBuilder mb = MeshBuilder.Create();
            System.Random rng = new System.Random(777);
            AddTaperedTube(
                mb,
                new Vector3(-1.8f, 0.22f, 0f),
                new Vector3(1.8f, 0.20f, 0.15f),
                0.26f,
                0.21f,
                10,
                6,
                0f,
                Color.white,
                t => new Vector3(0f, Mathf.Sin(t * Mathf.PI) * 0.04f, Mathf.Sin(t * Mathf.PI) * 0.08f)
            );
            // Solid rounded end caps so cut log ends look natural
            AddPerturbedIcosphere(mb, new Vector3(-1.8f, 0.22f, 0f), new Vector3(0.08f, 0.25f, 0.25f), 1, 0.08f, rng, (p, n) => new Color(0.75f, 0.65f, 0.52f));
            AddPerturbedIcosphere(mb, new Vector3(1.8f, 0.20f, 0.15f), new Vector3(0.07f, 0.20f, 0.20f), 1, 0.08f, rng, (p, n) => new Color(0.75f, 0.65f, 0.52f));
            return mb.ToMesh("FallenLog", recalculateNormals: true);
        }

        private static Mesh BuildSteppingStoneMesh()
        {
            MeshBuilder mb = MeshBuilder.Create();
            System.Random rng = new System.Random(888);
            Color slate = new Color(0.34f, 0.35f, 0.31f, 1f);
            Color edgeMoss = new Color(0.24f, 0.34f, 0.17f, 1f);
            AddPerturbedIcosphere(mb, new Vector3(0f, 0.01f, 0f), new Vector3(0.42f, 0.07f, 0.34f), 2, 0.14f, rng, (pos, norm) =>
            {
                return Color.Lerp(edgeMoss, slate, SmoothStep(0.35f, 0.9f, norm.y));
            });
            return mb.ToMesh("SteppingStone", recalculateNormals: true);
        }

        private static Mesh BuildBenchMesh()
        {
            MeshBuilder mb = MeshBuilder.Create();
            // 4 legs
            AddBox(mb, new Vector3(-0.68f, 0.21f, -0.18f), new Vector3(0.08f, 0.42f, 0.08f), Quaternion.identity, Color.white);
            AddBox(mb, new Vector3(0.68f, 0.21f, -0.18f), new Vector3(0.08f, 0.42f, 0.08f), Quaternion.identity, Color.white);
            AddBox(mb, new Vector3(-0.68f, 0.21f, 0.18f), new Vector3(0.08f, 0.42f, 0.08f), Quaternion.identity, Color.white);
            AddBox(mb, new Vector3(0.68f, 0.21f, 0.18f), new Vector3(0.08f, 0.42f, 0.08f), Quaternion.identity, Color.white);

            // 3 seat planks
            for (int i = -1; i <= 1; i++)
            {
                AddBox(mb, new Vector3(0f, 0.44f, i * 0.14f), new Vector3(1.64f, 0.055f, 0.12f), Quaternion.identity, Color.white);
            }

            // Backrest supports + 2 backrest planks (angled gently back)
            Quaternion backRot = Quaternion.Euler(-12f, 0f, 0f);
            AddBox(mb, new Vector3(-0.66f, 0.68f, 0.25f), new Vector3(0.07f, 0.52f, 0.07f), backRot, Color.white);
            AddBox(mb, new Vector3(0.66f, 0.68f, 0.25f), new Vector3(0.07f, 0.52f, 0.07f), backRot, Color.white);
            AddBox(mb, new Vector3(0f, 0.72f, 0.24f), new Vector3(1.62f, 0.11f, 0.045f), backRot, Color.white);
            AddBox(mb, new Vector3(0f, 0.88f, 0.275f), new Vector3(1.62f, 0.11f, 0.045f), backRot, Color.white);

            return mb.ToMesh("ForestBench", recalculateNormals: false);
        }

        private static Mesh BuildSunShaftConeMesh()
        {
            MeshBuilder mb = MeshBuilder.Create();
            const int segs = 20;
            const float height = 18f;
            const float bottomRadius = 1.8f;
            const float topRadius = 0.55f;

            for (int row = 0; row <= 1; row++)
            {
                float t = row;
                float y = Mathf.Lerp(-height * 0.5f, height * 0.5f, t);
                float rad = Mathf.Lerp(bottomRadius, topRadius, t);
                for (int s = 0; s <= segs; s++)
                {
                    float u = (float)s / segs;
                    float a = u * Mathf.PI * 2f;
                    Vector3 n = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                    mb.Verts.Add(new Vector3(n.x * rad, y, n.z * rad));
                    mb.Normals.Add(n);
                    mb.UVs.Add(new Vector2(u, t));
                    mb.Colors.Add(Color.white);
                }
            }

            int stride = segs + 1;
            for (int s = 0; s < segs; s++)
            {
                mb.Tris.Add(s);
                mb.Tris.Add(stride + s);
                mb.Tris.Add(s + 1);

                mb.Tris.Add(s + 1);
                mb.Tris.Add(stride + s);
                mb.Tris.Add(stride + s + 1);
            }
            return mb.ToMesh("SunShaftCone", recalculateNormals: false);
        }

        private static Mesh BuildStylizedHandMesh(float handednessSign)
        {
            MeshBuilder mb = MeshBuilder.Create();
            System.Random rng = new System.Random(handednessSign < 0 ? 31 : 37);
            Color skin = Color.white;

            // Smooth organic palm ellipsoid + wrist joint + elliptical forearm
            int wristStart = mb.Verts.Count;
            AddTaperedTube(mb, new Vector3(0f, -0.010f, -0.15f), new Vector3(0f, -0.002f, -0.005f), 0.032f, 0.028f, 10, 4, 0f, skin, null);
            for (int v = wristStart; v < mb.Verts.Count; v++)
            {
                Vector3 p = mb.Verts[v];
                p.y *= 0.62f;
                mb.Verts[v] = p;
            }
            AddPerturbedIcosphere(mb, new Vector3(0f, -0.006f, -0.15f), new Vector3(0.032f, 0.020f, 0.015f), 1, 0f, rng, (p, n) => skin);
            AddPerturbedIcosphere(mb, new Vector3(0f, -0.001f, -0.008f), new Vector3(0.031f, 0.017f, 0.024f), 2, 0f, rng, (p, n) => skin);
            AddPerturbedIcosphere(mb, new Vector3(0f, 0f, 0.026f), new Vector3(0.041f, 0.015f, 0.048f), 2, 0f, rng, (p, n) => skin);

            // 4 smoothly tapered curved fingers
            float[] xOffsets = { -0.026f, -0.009f, 0.009f, 0.026f };
            float[] lengths = { 0.056f, 0.064f, 0.060f, 0.048f };
            for (int i = 0; i < 4; i++)
            {
                float x = xOffsets[i] * handednessSign;
                Vector3 knuckle = new Vector3(x, 0.0f, 0.064f);
                Vector3 mid = new Vector3(x, -0.008f, 0.064f + lengths[i] * 0.55f);
                Vector3 tip = new Vector3(x, -0.022f, 0.064f + lengths[i]);
                AddTaperedTube(mb, knuckle, mid, 0.0085f, 0.0075f, 7, 2, 0f, skin, null);
                AddTaperedTube(mb, mid, tip, 0.0075f, 0.006f, 7, 2, 0f, skin, null);
                AddPerturbedIcosphere(mb, tip, Vector3.one * 0.0062f, 1, 0f, rng, (p, n) => skin);
            }

            // Smooth angled thumb
            Vector3 thumbBase = new Vector3(-0.032f * handednessSign, -0.002f, 0.015f);
            Vector3 thumbTip = new Vector3(-0.056f * handednessSign, -0.009f, 0.056f);
            AddTaperedTube(mb, thumbBase, thumbTip, 0.010f, 0.007f, 7, 2, 0f, skin, null);
            AddPerturbedIcosphere(mb, thumbTip, Vector3.one * 0.0072f, 1, 0f, rng, (p, n) => skin);

            return mb.ToMesh(handednessSign < 0 ? "AvatarHand_Left" : "AvatarHand_Right", recalculateNormals: true);
        }

        private static Mesh BuildFirstPersonTorsoMesh()
        {
            MeshBuilder mb = MeshBuilder.Create();
            System.Random rng = new System.Random(41);
            // Smooth rounded upper-chest / shoulders / soft collar silhouette
            AddPerturbedIcosphere(mb, new Vector3(0f, -0.23f, 0.02f), new Vector3(0.20f, 0.22f, 0.115f), 2, 0f, rng, (p, n) => Color.white);
            AddPerturbedIcosphere(mb, new Vector3(-0.16f, -0.15f, 0.01f), new Vector3(0.085f, 0.095f, 0.085f), 2, 0f, rng, (p, n) => Color.white);
            AddPerturbedIcosphere(mb, new Vector3(0.16f, -0.15f, 0.01f), new Vector3(0.085f, 0.095f, 0.085f), 2, 0f, rng, (p, n) => Color.white);
            return mb.ToMesh("AvatarTorso", recalculateNormals: true);
        }

        private static List<Mesh> BuildMeadowGrassChunks(System.Random rng)
        {
            const int gridCount = 4;
            const float chunkSpan = 18f;
            const float minCoord = -36f;
            MeshBuilder[,] buckets = new MeshBuilder[gridCount, gridCount];
            for (int gx = 0; gx < gridCount; gx++)
                for (int gz = 0; gz < gridCount; gz++)
                    buckets[gx, gz] = MeshBuilder.Create();

            Color baseDark = new Color(0.15f, 0.30f, 0.10f, 0.0f);
            Color tipBright = new Color(0.37f, 0.56f, 0.19f, 1.0f);
            Color tipGold = new Color(0.47f, 0.62f, 0.21f, 1.0f);

            const int tuftCount = 2800;
            for (int i = 0; i < tuftCount; i++)
            {
                float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                // Denser near/mid meadow (2..18 m) with soft taper out to 28 m
                float dist = Mathf.Lerp(2.0f, 28.0f, Mathf.Pow((float)rng.NextDouble(), 0.92f));
                float x = Mathf.Cos(angle) * dist;
                float z = Mathf.Sin(angle) * dist;
                float y = SampleGroundHeight(x, z);

                int bx = Mathf.Clamp(Mathf.FloorToInt((x - minCoord) / chunkSpan), 0, gridCount - 1);
                int bz = Mathf.Clamp(Mathf.FloorToInt((z - minCoord) / chunkSpan), 0, gridCount - 1);
                MeshBuilder mb = buckets[bx, bz];

                int blades = 3;
                float tuftHeight = 0.23f + (float)rng.NextDouble() * 0.22f;
                Color tip = Color.Lerp(tipBright, tipGold, (float)rng.NextDouble() * 0.55f);

                for (int b = 0; b < blades; b++)
                {
                    float yaw = (float)rng.NextDouble() * 360f;
                    float bend = 0.05f + (float)rng.NextDouble() * 0.09f;
                    Vector3 bladeOffset = new Vector3(
                        (float)(rng.NextDouble() - 0.5) * 0.10f,
                        0f,
                        (float)(rng.NextDouble() - 0.5) * 0.10f
                    );
                    AddArchedBlade(
                        mb,
                        new Vector3(x + bladeOffset.x, y - 0.02f, z + bladeOffset.z),
                        Quaternion.Euler(0f, yaw, 0f),
                        0.062f,
                        tuftHeight * (0.85f + (float)rng.NextDouble() * 0.30f),
                        bend,
                        1,
                        baseDark,
                        tip
                    );
                }
            }

            List<Mesh> result = new List<Mesh>();
            int idx = 0;
            for (int gx = 0; gx < gridCount; gx++)
            {
                for (int gz = 0; gz < gridCount; gz++)
                {
                    if (buckets[gx, gz].Verts.Count > 0)
                    {
                        result.Add(SaveMeshAsset($"GrassChunk_{idx}.asset", buckets[gx, gz].ToMesh($"GrassChunk_{idx}", recalculateNormals: true)));
                        idx++;
                    }
                }
            }
            return result;
        }

        private static List<Mesh> BuildWildflowerChunks(System.Random rng)
        {
            const int gridCount = 2;
            const float chunkSpan = 30f;
            const float minCoord = -30f;
            MeshBuilder[,] buckets = new MeshBuilder[gridCount, gridCount];
            for (int gx = 0; gx < gridCount; gx++)
                for (int gz = 0; gz < gridCount; gz++)
                    buckets[gx, gz] = MeshBuilder.Create();

            Color stemBase = new Color(0.18f, 0.34f, 0.12f, 0.0f);
            Color stemTop = new Color(0.28f, 0.46f, 0.16f, 0.9f);
            Color[] flowerColors =
            {
                new Color(0.78f, 0.76f, 0.70f, 1.0f), // Soft daisy white (non-clipping in Gamma)
                new Color(0.80f, 0.66f, 0.14f, 1.0f), // Warm buttercup yellow
                new Color(0.56f, 0.50f, 0.80f, 1.0f), // Wildflower lavender
                new Color(0.76f, 0.50f, 0.62f, 1.0f)  // Soft meadow clover rose
            };

            const int clusterCount = 18;
            Vector2[] clusterCenters = new Vector2[clusterCount];
            for (int c = 0; c < clusterCount; c++)
            {
                float a = ((float)c / clusterCount) * Mathf.PI * 2f + (float)rng.NextDouble() * 0.25f;
                float r = Mathf.Lerp(3.6f, 20.5f, (float)rng.NextDouble());
                clusterCenters[c] = new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
            }

            const int flowerCount = 460;
            for (int i = 0; i < flowerCount; i++)
            {
                float x, z;
                if (i < 320)
                {
                    Vector2 cc = clusterCenters[i % clusterCount];
                    float ca = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float cr = (float)rng.NextDouble() * 2.6f;
                    x = cc.x + Mathf.Cos(ca) * cr;
                    z = cc.y + Mathf.Sin(ca) * cr;
                }
                else
                {
                    float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float dist = Mathf.Lerp(2.8f, 23.0f, (float)rng.NextDouble());
                    x = Mathf.Cos(angle) * dist;
                    z = Mathf.Sin(angle) * dist;
                }
                float y = SampleGroundHeight(x, z);

                int bx = Mathf.Clamp(Mathf.FloorToInt((x - minCoord) / chunkSpan), 0, gridCount - 1);
                int bz = Mathf.Clamp(Mathf.FloorToInt((z - minCoord) / chunkSpan), 0, gridCount - 1);
                MeshBuilder mb = buckets[bx, bz];

                float stemH = 0.22f + (float)rng.NextDouble() * 0.16f;
                float yaw = (float)rng.NextDouble() * 360f;
                Vector3 pos = new Vector3(x, y - 0.01f, z);
                AddArchedBlade(mb, pos, Quaternion.Euler(0f, yaw, 0f), 0.024f, stemH, 0.04f, 2, stemBase, stemTop);

                Color petalCol = flowerColors[i % flowerColors.Length];
                Vector3 blossomCenter = pos + Quaternion.Euler(0f, yaw, 0f) * new Vector3(0f, stemH, 0.04f);
                AddFlowerBlossom(mb, blossomCenter, 0.052f + (float)rng.NextDouble() * 0.022f, petalCol);
            }

            List<Mesh> result = new List<Mesh>();
            int idx = 0;
            for (int gx = 0; gx < gridCount; gx++)
            {
                for (int gz = 0; gz < gridCount; gz++)
                {
                    if (buckets[gx, gz].Verts.Count > 0)
                    {
                        result.Add(SaveMeshAsset($"WildflowerChunk_{idx}.asset", buckets[gx, gz].ToMesh($"WildflowerChunk_{idx}", recalculateNormals: true)));
                        idx++;
                    }
                }
            }
            return result;
        }

        // =====================================================================
        // Geometry Primitives Helpers
        // =====================================================================
        private static void AddTaperedTube(
            MeshBuilder mb,
            Vector3 start,
            Vector3 end,
            float rStart,
            float rEnd,
            int radialSegs,
            int heightSegs,
            float rootFlare,
            Color color,
            Func<float, Vector3> midOffset)
        {
            Vector3 axis = (end - start).normalized;
            Vector3 tangent = Vector3.Cross(axis, Mathf.Abs(axis.y) < 0.9f ? Vector3.up : Vector3.right).normalized;
            Vector3 bitangent = Vector3.Cross(axis, tangent).normalized;

            int baseVert = mb.Verts.Count;
            for (int h = 0; h <= heightSegs; h++)
            {
                float t = (float)h / heightSegs;
                Vector3 center = Vector3.Lerp(start, end, t);
                if (midOffset != null) center += midOffset(t);

                float rad = Mathf.Lerp(rStart, rEnd, t);
                if (rootFlare > 0f && t < 0.25f)
                {
                    float flareT = 1f - (t / 0.25f);
                    rad += rootFlare * flareT * flareT;
                }

                for (int r = 0; r <= radialSegs; r++)
                {
                    float u = (float)r / radialSegs;
                    float a = u * Mathf.PI * 2f;
                    Vector3 dir = tangent * Mathf.Cos(a) + bitangent * Mathf.Sin(a);
                    mb.Verts.Add(center + dir * rad);
                    mb.UVs.Add(new Vector2(u, t));
                    mb.Colors.Add(color);
                }
            }

            int stride = radialSegs + 1;
            for (int h = 0; h < heightSegs; h++)
            {
                int rowA = baseVert + h * stride;
                int rowB = rowA + stride;
                for (int r = 0; r < radialSegs; r++)
                {
                    mb.Tris.Add(rowA + r);
                    mb.Tris.Add(rowB + r);
                    mb.Tris.Add(rowA + r + 1);

                    mb.Tris.Add(rowA + r + 1);
                    mb.Tris.Add(rowB + r);
                    mb.Tris.Add(rowB + r + 1);
                }
            }
        }

        private static void AddPerturbedIcosphere(
            MeshBuilder mb,
            Vector3 center,
            Vector3 scale,
            int subdivisions,
            float jitterAmount,
            System.Random rng,
            Func<Vector3, Vector3, Color> vertexColorFn)
        {
            float t = (1f + Mathf.Sqrt(5f)) * 0.5f;
            List<Vector3> verts = new List<Vector3>
            {
                new Vector3(-1,  t,  0).normalized, new Vector3( 1,  t,  0).normalized,
                new Vector3(-1, -t,  0).normalized, new Vector3( 1, -t,  0).normalized,
                new Vector3( 0, -1,  t).normalized, new Vector3( 0,  1,  t).normalized,
                new Vector3( 0, -1, -t).normalized, new Vector3( 0,  1, -t).normalized,
                new Vector3( t,  0, -1).normalized, new Vector3( t,  0,  1).normalized,
                new Vector3(-t,  0, -1).normalized, new Vector3(-t,  0,  1).normalized
            };

            List<int> tris = new List<int>
            {
                0,11,5,  0,5,1,   0,1,7,   0,7,10,  0,10,11,
                1,5,9,   5,11,4,  11,10,2, 10,7,6,  7,1,8,
                3,9,4,   3,4,2,   3,2,6,   3,6,8,   3,8,9,
                4,9,5,   2,4,11,  6,2,10,  8,6,7,   9,8,1
            };

            for (int s = 0; s < subdivisions; s++)
            {
                Dictionary<long, int> midpointCache = new Dictionary<long, int>();
                List<int> nextTris = new List<int>(tris.Count * 4);
                for (int i = 0; i < tris.Count; i += 3)
                {
                    int a = tris[i];
                    int b = tris[i + 1];
                    int c = tris[i + 2];
                    int ab = GetMidpoint(a, b, verts, midpointCache);
                    int bc = GetMidpoint(b, c, verts, midpointCache);
                    int ca = GetMidpoint(c, a, verts, midpointCache);
                    nextTris.Add(a); nextTris.Add(ab); nextTris.Add(ca);
                    nextTris.Add(b); nextTris.Add(bc); nextTris.Add(ab);
                    nextTris.Add(c); nextTris.Add(ca); nextTris.Add(bc);
                    nextTris.Add(ab); nextTris.Add(bc); nextTris.Add(ca);
                }
                tris = nextTris;
            }

            float phaseA = (float)(rng.NextDouble() * 6.28);
            float phaseB = (float)(rng.NextDouble() * 6.28);
            int baseVert = mb.Verts.Count;
            for (int i = 0; i < verts.Count; i++)
            {
                Vector3 n = verts[i];
                float disp = 1f + jitterAmount * (
                    Mathf.Sin(n.x * 3.7f + phaseA) * Mathf.Cos(n.z * 3.3f + phaseB) * 0.6f +
                    Mathf.Sin(n.y * 4.9f - phaseA) * 0.4f);
                Vector3 pos = center + Vector3.Scale(n * disp, scale);
                mb.Verts.Add(pos);
                mb.UVs.Add(new Vector2(0.5f + Mathf.Atan2(n.z, n.x) / (2f * Mathf.PI), 0.5f + n.y * 0.5f));
                mb.Colors.Add(vertexColorFn(pos, n));
            }

            for (int i = 0; i < tris.Count; i++)
            {
                mb.Tris.Add(baseVert + tris[i]);
            }
        }

        private static int GetMidpoint(int i0, int i1, List<Vector3> verts, Dictionary<long, int> cache)
        {
            int smaller = Mathf.Min(i0, i1);
            int greater = Mathf.Max(i0, i1);
            long key = ((long)smaller << 32) + greater;
            if (cache.TryGetValue(key, out int idx)) return idx;

            Vector3 mid = ((verts[i0] + verts[i1]) * 0.5f).normalized;
            idx = verts.Count;
            verts.Add(mid);
            cache[key] = idx;
            return idx;
        }

        private static void AddArchedBlade(
            MeshBuilder mb,
            Vector3 root,
            Quaternion rot,
            float baseWidth,
            float height,
            float forwardBend,
            int segs,
            Color baseColor,
            Color tipColor)
        {
            int baseVert = mb.Verts.Count;
            for (int s = 0; s <= segs; s++)
            {
                float t = (float)s / segs;
                float w = baseWidth * (1f - t * 0.92f) * 0.5f;
                float y = height * t;
                float z = forwardBend * t * t;
                Color col = Color.Lerp(baseColor, tipColor, t);

                Vector3 left = root + rot * new Vector3(-w, y, z);
                Vector3 right = root + rot * new Vector3(w, y, z);
                mb.Verts.Add(left);
                mb.Verts.Add(right);
                mb.UVs.Add(new Vector2(0f, t));
                mb.UVs.Add(new Vector2(1f, t));
                mb.Colors.Add(col);
                mb.Colors.Add(col);
            }

            for (int s = 0; s < segs; s++)
            {
                int i = baseVert + s * 2;
                mb.Tris.Add(i); mb.Tris.Add(i + 2); mb.Tris.Add(i + 1);
                mb.Tris.Add(i + 1); mb.Tris.Add(i + 2); mb.Tris.Add(i + 3);
            }
        }

        private static void AddFlowerBlossom(MeshBuilder mb, Vector3 center, float radius, Color petalColor)
        {
            int baseVert = mb.Verts.Count;
            Color centerCol = new Color(0.84f, 0.66f, 0.14f, 1.0f);
            mb.Verts.Add(center + Vector3.up * 0.01f);
            mb.UVs.Add(new Vector2(0.5f, 0.5f));
            mb.Colors.Add(centerCol);

            const int petals = 5;
            for (int p = 0; p < petals; p++)
            {
                float a = ((float)p / petals) * Mathf.PI * 2f;
                Vector3 pt = center + new Vector3(Mathf.Cos(a) * radius, 0.005f, Mathf.Sin(a) * radius);
                mb.Verts.Add(pt);
                mb.UVs.Add(new Vector2(0.5f + 0.5f * Mathf.Cos(a), 0.5f + 0.5f * Mathf.Sin(a)));
                mb.Colors.Add(petalColor);
            }

            for (int p = 0; p < petals; p++)
            {
                int n = (p + 1) % petals;
                mb.Tris.Add(baseVert);
                mb.Tris.Add(baseVert + 1 + n);
                mb.Tris.Add(baseVert + 1 + p);
            }
        }

        private static void AddBox(MeshBuilder mb, Vector3 center, Vector3 size, Quaternion rot, Color color)
        {
            Vector3 h = size * 0.5f;
            Vector3[] corners =
            {
                new Vector3(-h.x, -h.y, -h.z), new Vector3( h.x, -h.y, -h.z),
                new Vector3( h.x,  h.y, -h.z), new Vector3(-h.x,  h.y, -h.z),
                new Vector3(-h.x, -h.y,  h.z), new Vector3( h.x, -h.y,  h.z),
                new Vector3( h.x,  h.y,  h.z), new Vector3(-h.x,  h.y,  h.z)
            };
            int[][] faces =
            {
                new[] { 0, 3, 2, 1 }, // -Z
                new[] { 5, 6, 7, 4 }, // +Z
                new[] { 4, 7, 3, 0 }, // -X
                new[] { 1, 2, 6, 5 }, // +X
                new[] { 3, 7, 6, 2 }, // +Y
                new[] { 4, 0, 1, 5 }  // -Y
            };
            Vector3[] normals =
            {
                Vector3.back, Vector3.forward, Vector3.left, Vector3.right, Vector3.up, Vector3.down
            };

            for (int f = 0; f < 6; f++)
            {
                int baseV = mb.Verts.Count;
                Vector3 n = rot * normals[f];
                for (int c = 0; c < 4; c++)
                {
                    mb.Verts.Add(center + rot * corners[faces[f][c]]);
                    mb.Normals.Add(n);
                    mb.UVs.Add(new Vector2((c == 1 || c == 2) ? 1f : 0f, (c >= 2) ? 1f : 0f));
                    mb.Colors.Add(color);
                }
                mb.Tris.Add(baseV); mb.Tris.Add(baseV + 1); mb.Tris.Add(baseV + 2);
                mb.Tris.Add(baseV); mb.Tris.Add(baseV + 2); mb.Tris.Add(baseV + 3);
            }
        }

        // =====================================================================
        // Prefabs
        // =====================================================================
        private static GameObject SaveTwoPartTreePrefab(
            string filename,
            Mesh trunkMesh,
            Material trunkMat,
            Mesh foliageMesh,
            Material foliageMat)
        {
            GameObject root = new GameObject(Path.GetFileNameWithoutExtension(filename));
            root.isStatic = true;

            GameObject trunk = new GameObject("Trunk");
            trunk.transform.SetParent(root.transform);
            trunk.isStatic = true;
            trunk.AddComponent<MeshFilter>().sharedMesh = trunkMesh;
            MeshRenderer tMr = trunk.AddComponent<MeshRenderer>();
            tMr.sharedMaterial = trunkMat;
            tMr.shadowCastingMode = ShadowCastingMode.On;

            GameObject foliage = new GameObject("Foliage");
            foliage.transform.SetParent(root.transform);
            foliage.isStatic = true;
            foliage.AddComponent<MeshFilter>().sharedMesh = foliageMesh;
            MeshRenderer fMr = foliage.AddComponent<MeshRenderer>();
            fMr.sharedMaterial = foliageMat;
            fMr.shadowCastingMode = ShadowCastingMode.On;

            string path = $"{PrefabDir}/{filename}";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            return prefab;
        }

        private static GameObject SaveSingleMeshPrefab(string filename, Mesh mesh, Material mat, bool addCollider)
        {
            GameObject root = new GameObject(Path.GetFileNameWithoutExtension(filename));
            root.isStatic = true;
            root.AddComponent<MeshFilter>().sharedMesh = mesh;
            root.AddComponent<MeshRenderer>().sharedMaterial = mat;
            if (addCollider) root.AddComponent<MeshCollider>().sharedMesh = mesh;

            string path = $"{PrefabDir}/{filename}";
            GameObject prefab = PrefabUtility.SaveAsPrefabAsset(root, path);
            UnityEngine.Object.DestroyImmediate(root);
            return prefab;
        }

        // =====================================================================
        // Clearing Forest, Props & Atmospheric Composition
        // =====================================================================
        private static void PlaceClearingForest(
            Transform parent,
            System.Random rng,
            GameObject pinePrefab,
            GameObject birchPrefab,
            GameObject oakPrefab,
            GameObject pineFarPrefab,
            GameObject birchFarPrefab,
            GameObject oakFarPrefab)
        {
            GameObject treesRoot = new GameObject("Trees");
            treesRoot.transform.SetParent(parent);

            List<Vector2> placed = new List<Vector2>();

            // Inner sunlit clearing framing ring (full-detail, casts dappled shadows onto clearing meadow)
            PlaceTreeRing(treesRoot.transform, placed, rng, birchPrefab, oakPrefab, pinePrefab,
                targetCount: 24, rMin: 14.8f, rMax: 22.5f, forwardMinDist: 23.0f, minSpacing: 3.8f,
                scaleMin: 0.90f, scaleMax: 1.18f, castShadows: true, receiveShadows: true, birchBias: 0.50f);

            // Mid-near woodland ring (full-detail, outside Quest 22m shadowDistance -> zero shadow-pass cost)
            PlaceTreeRing(treesRoot.transform, placed, rng, birchPrefab, oakPrefab, pinePrefab,
                targetCount: 46, rMin: 22.0f, rMax: 31.0f, forwardMinDist: 24.5f, minSpacing: 3.4f,
                scaleMin: 0.95f, scaleMax: 1.30f, castShadows: false, receiveShadows: true, birchBias: 0.30f);

            // Mid-far lush woodland ring (lightweight far-tier mesh, zero shadow cast/receive cost)
            PlaceTreeRing(treesRoot.transform, placed, rng, birchFarPrefab, oakFarPrefab, pineFarPrefab,
                targetCount: 70, rMin: 30.0f, rMax: 44.0f, forwardMinDist: 25.5f, minSpacing: 3.4f,
                scaleMin: 1.05f, scaleMax: 1.42f, castShadows: false, receiveShadows: false, birchBias: 0.28f);

            // Outer hillside forest backdrop ring (lightweight far-tier mesh, closes horizon completely)
            PlaceTreeRing(treesRoot.transform, placed, rng, birchFarPrefab, oakFarPrefab, pineFarPrefab,
                targetCount: 175, rMin: 42.0f, rMax: 78.0f, forwardMinDist: 29.0f, minSpacing: 3.5f,
                scaleMin: 1.25f, scaleMax: 1.90f, castShadows: false, receiveShadows: false, birchBias: 0.22f);
        }

        private static void PlaceTreeRing(
            Transform parent,
            List<Vector2> placed,
            System.Random rng,
            GameObject birchPrefab,
            GameObject oakPrefab,
            GameObject pinePrefab,
            int targetCount,
            float rMin,
            float rMax,
            float forwardMinDist,
            float minSpacing,
            float scaleMin,
            float scaleMax,
            bool castShadows,
            bool receiveShadows,
            float birchBias)
        {
            int count = 0;
            int attempts = 0;
            while (count < targetCount && attempts < targetCount * 22)
            {
                attempts++;
                float angle = (float)(rng.NextDouble() * Math.PI * 2.0);
                float r = Mathf.Lerp(rMin, rMax, (float)rng.NextDouble());
                float x = Mathf.Sin(angle) * r;
                float z = Mathf.Cos(angle) * r;

                if (IsInForwardVistaCorridor(x, z, forwardMinDist)) continue;

                // Keep a small sunlight gap along the diagonal sun direction (~130 deg -> from (-X, +Z) side)
                // so warm sunbeams stream cleanly onto the clearing meadow
                float sunGapDist = Mathf.Abs(x * 0.64f + z * 0.77f);
                if (x < -10f && z > 4f && z < 16f && sunGapDist < 3.5f && r < 22f) continue;

                bool tooClose = false;
                Vector2 p = new Vector2(x, z);
                for (int i = 0; i < placed.Count; i++)
                {
                    if ((placed[i] - p).sqrMagnitude < minSpacing * minSpacing)
                    {
                        tooClose = true;
                        break;
                    }
                }
                if (tooClose) continue;

                placed.Add(p);
                count++;

                double roll = rng.NextDouble();
                GameObject prefab = roll < birchBias ? birchPrefab : (roll < birchBias + 0.35 ? oakPrefab : pinePrefab);
                GameObject tree = (GameObject)PrefabUtility.InstantiatePrefab(prefab, parent);
                float y = SampleGroundHeight(x, z) - 0.08f;
                tree.transform.position = new Vector3(x, y, z);
                tree.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                float sc = Mathf.Lerp(scaleMin, scaleMax, (float)rng.NextDouble());
                tree.transform.localScale = new Vector3(sc, sc * Mathf.Lerp(0.92f, 1.12f, (float)rng.NextDouble()), sc);

                if (!castShadows || !receiveShadows)
                {
                    foreach (MeshRenderer mr in tree.GetComponentsInChildren<MeshRenderer>())
                    {
                        if (!castShadows) mr.shadowCastingMode = ShadowCastingMode.Off;
                        if (!receiveShadows) mr.receiveShadows = false;
                    }
                }
            }
        }

        private static void PlaceClearingProps(
            Transform parent,
            System.Random rng,
            Mesh rockMeshA,
            Mesh rockMeshB,
            Material rockMat,
            Mesh bushMesh,
            Material foliageMat,
            Mesh fernMesh,
            Material grassMat,
            Mesh logMesh,
            Material pineBarkMat,
            Mesh stoneMesh,
            GameObject benchPrefab)
        {
            GameObject propsRoot = new GameObject("NaturalProps");
            propsRoot.transform.SetParent(parent);

            // 6 mossy boulder clusters with ferns/bushes around the clearing rim
            Vector2[] rockClusters =
            {
                new Vector2(-9.5f, 5.2f),
                new Vector2(10.2f, 4.8f),
                new Vector2(-11.8f, 14.5f),
                new Vector2(12.4f, 13.8f),
                new Vector2(-7.8f, -8.5f),
                new Vector2(9.4f, -7.2f)
            };

            for (int i = 0; i < rockClusters.Length; i++)
            {
                Vector2 rc = rockClusters[i];
                float ry = SampleGroundHeight(rc.x, rc.y);

                GameObject rockGo = new GameObject($"MossyBoulder_{i}");
                rockGo.transform.SetParent(propsRoot.transform);
                rockGo.isStatic = true;
                rockGo.transform.position = new Vector3(rc.x, ry - 0.04f, rc.y);
                rockGo.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                float rScale = 0.85f + (float)rng.NextDouble() * 0.55f;
                rockGo.transform.localScale = Vector3.one * rScale;
                rockGo.AddComponent<MeshFilter>().sharedMesh = (i % 2 == 0) ? rockMeshA : rockMeshB;
                rockGo.AddComponent<MeshRenderer>().sharedMaterial = rockMat;

                // Companion smaller rock
                GameObject subRock = new GameObject($"MossyRockSmall_{i}");
                subRock.transform.SetParent(propsRoot.transform);
                subRock.isStatic = true;
                Vector2 off = new Vector2(Mathf.Cos(i * 1.4f), Mathf.Sin(i * 1.4f)) * 1.15f;
                subRock.transform.position = new Vector3(rc.x + off.x, SampleGroundHeight(rc.x + off.x, rc.y + off.y) - 0.03f, rc.y + off.y);
                subRock.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                subRock.transform.localScale = Vector3.one * (0.48f + (float)rng.NextDouble() * 0.24f);
                subRock.AddComponent<MeshFilter>().sharedMesh = (i % 2 == 1) ? rockMeshA : rockMeshB;
                subRock.AddComponent<MeshRenderer>().sharedMaterial = rockMat;

                // Companion ferns & bushes
                for (int f = 0; f < 2; f++)
                {
                    float fa = i * 1.1f + f * 2.1f;
                    float fx = rc.x + Mathf.Cos(fa) * 1.35f;
                    float fz = rc.y + Mathf.Sin(fa) * 1.35f;
                    GameObject fernGo = new GameObject($"Fern_{i}_{f}");
                    fernGo.transform.SetParent(propsRoot.transform);
                    fernGo.isStatic = true;
                    fernGo.transform.position = new Vector3(fx, SampleGroundHeight(fx, fz), fz);
                    fernGo.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                    fernGo.transform.localScale = Vector3.one * (0.85f + (float)rng.NextDouble() * 0.4f);
                    fernGo.AddComponent<MeshFilter>().sharedMesh = fernMesh;
                    MeshRenderer fMr = fernGo.AddComponent<MeshRenderer>();
                    fMr.sharedMaterial = grassMat;
                    fMr.shadowCastingMode = ShadowCastingMode.Off;
                }
            }

            // Lush border shrubs along clearing edge (avoiding central forward cone; shadows off > 18m)
            for (int b = 0; b < 36; b++)
            {
                float angle = ((float)b / 36f) * Mathf.PI * 2f + 0.14f;
                float r = 13.5f + (float)(rng.NextDouble() * 8.5);
                float bx = Mathf.Sin(angle) * r;
                float bz = Mathf.Cos(angle) * r;
                if (IsInForwardVistaCorridor(bx, bz, 20f)) continue;

                GameObject bushGo = new GameObject($"ForestBush_{b}");
                bushGo.transform.SetParent(propsRoot.transform);
                bushGo.isStatic = true;
                bushGo.transform.position = new Vector3(bx, SampleGroundHeight(bx, bz) - 0.05f, bz);
                bushGo.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                bushGo.transform.localScale = Vector3.one * (0.90f + (float)rng.NextDouble() * 0.75f);
                bushGo.AddComponent<MeshFilter>().sharedMesh = bushMesh;
                MeshRenderer bMr = bushGo.AddComponent<MeshRenderer>();
                bMr.sharedMaterial = foliageMat;
                if (r > 18.0f) bMr.shadowCastingMode = ShadowCastingMode.Off;
            }

            // Perimeter forest ferns to soften tree-base transitions
            for (int f = 0; f < 16; f++)
            {
                float angle = ((float)f / 16f) * Mathf.PI * 2f + 0.22f;
                float r = 13.0f + (float)(rng.NextDouble() * 6.5);
                float fx = Mathf.Sin(angle) * r;
                float fz = Mathf.Cos(angle) * r;
                if (IsInForwardVistaCorridor(fx, fz, 19.5f)) continue;

                GameObject edgeFern = new GameObject($"EdgeFern_{f}");
                edgeFern.transform.SetParent(propsRoot.transform);
                edgeFern.isStatic = true;
                edgeFern.transform.position = new Vector3(fx, SampleGroundHeight(fx, fz), fz);
                edgeFern.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                edgeFern.transform.localScale = Vector3.one * (0.85f + (float)rng.NextDouble() * 0.45f);
                edgeFern.AddComponent<MeshFilter>().sharedMesh = fernMesh;
                MeshRenderer efMr = edgeFern.AddComponent<MeshRenderer>();
                efMr.sharedMaterial = grassMat;
                efMr.shadowCastingMode = ShadowCastingMode.Off;
            }

            // Weathered Fallen Log (left clearing midground)
            GameObject logGo = new GameObject("FallenLog");
            logGo.transform.SetParent(propsRoot.transform);
            logGo.isStatic = true;
            logGo.transform.position = new Vector3(-8.5f, SampleGroundHeight(-8.5f, 9.5f), 9.5f);
            logGo.transform.rotation = Quaternion.Euler(0f, 34f, 0f);
            logGo.AddComponent<MeshFilter>().sharedMesh = logMesh;
            logGo.AddComponent<MeshRenderer>().sharedMaterial = pineBarkMat;

            // Serene Wooden Bench (right clearing midground, angled toward clearing)
            GameObject benchGo = (GameObject)PrefabUtility.InstantiatePrefab(benchPrefab, propsRoot.transform);
            benchGo.transform.position = new Vector3(6.2f, SampleGroundHeight(6.2f, 8.4f), 8.4f);
            benchGo.transform.rotation = Quaternion.Euler(0f, -142f, 0f);

            // Subtle natural stepping stones tucked off to the sides/rear (leaving central forward meadow lush and unbroken)
            float[] stoneAnglesDeg = { 72f, 125f, 180f, -125f, -72f };
            for (int s = 0; s < stoneAnglesDeg.Length; s++)
            {
                float a = stoneAnglesDeg[s] * Mathf.Deg2Rad;
                float dist = 3.25f + (s % 2) * 0.95f;
                float sx = Mathf.Sin(a) * dist;
                float sz = Mathf.Cos(a) * dist;
                GameObject stoneGo = new GameObject($"MeadowStone_{s}");
                stoneGo.transform.SetParent(propsRoot.transform);
                stoneGo.isStatic = true;
                stoneGo.transform.position = new Vector3(sx, SampleGroundHeight(sx, sz) - 0.015f, sz);
                stoneGo.transform.rotation = Quaternion.Euler(0f, (float)(rng.NextDouble() * 360.0), 0f);
                stoneGo.transform.localScale = Vector3.one * (0.65f + (float)rng.NextDouble() * 0.30f);
                stoneGo.AddComponent<MeshFilter>().sharedMesh = stoneMesh;
                MeshRenderer sMr = stoneGo.AddComponent<MeshRenderer>();
                sMr.sharedMaterial = rockMat;
                sMr.shadowCastingMode = ShadowCastingMode.Off;
            }
        }

        private static void PlaceSunShaftsAndParticles(
            Transform parent,
            Mesh shaftMesh,
            Material sunShaftMat,
            Material pollenMat,
            Material cloudMat)
        {
            GameObject atmoRoot = new GameObject("AtmosphereAndLightingFX");
            atmoRoot.transform.SetParent(parent);

            // 4 subtle golden sun shafts aligned with SunLight (38 deg pitch, 132 deg yaw)
            Vector3[] shaftPositions =
            {
                new Vector3(-9.5f, 4.8f, 10.5f),
                new Vector3(-11.8f, 5.2f, 13.8f),
                new Vector3(-8.8f, 4.6f, 5.8f),
                new Vector3(-13.2f, 5.8f, 17.2f)
            };
            Quaternion sunDirRot = Quaternion.Euler(38f, 132f, 0f);
            // Cylinder axis is +Y; rotate so +Y (narrow top) points up toward the sun (-light forward)
            Quaternion shaftRot = sunDirRot * Quaternion.Euler(90f, 0f, 0f);

            for (int i = 0; i < shaftPositions.Length; i++)
            {
                GameObject shaft = new GameObject($"SunShaft_{i}");
                shaft.transform.SetParent(atmoRoot.transform);
                shaft.transform.position = shaftPositions[i];
                shaft.transform.rotation = shaftRot;
                shaft.transform.localScale = new Vector3(1.1f + (i % 2) * 0.35f, 1.0f, 1.1f + (i % 2) * 0.35f);
                shaft.AddComponent<MeshFilter>().sharedMesh = shaftMesh;
                MeshRenderer mr = shaft.AddComponent<MeshRenderer>();
                mr.sharedMaterial = sunShaftMat;
                mr.shadowCastingMode = ShadowCastingMode.Off;
                mr.receiveShadows = false;
            }

            // Gentle sunlit pollen motes drifting slowly across the meadow
            GameObject pollenGo = new GameObject("SunlitPollenParticles");
            pollenGo.transform.SetParent(atmoRoot.transform);
            pollenGo.transform.position = new Vector3(0f, 1.8f, 4.5f);
            ParticleSystem pollen = pollenGo.AddComponent<ParticleSystem>();
            var main = pollen.main;
            main.loop = true;
            main.prewarm = true;
            main.startLifetime = new ParticleSystem.MinMaxCurve(8f, 14f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.06f, 0.18f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.03f, 0.065f);
            main.startColor = new ParticleSystem.MinMaxGradient(
                new Color(1.0f, 0.98f, 0.88f, 0.35f),
                new Color(1.0f, 0.94f, 0.78f, 0.65f)
            );
            main.maxParticles = 35;
            main.simulationSpace = ParticleSystemSimulationSpace.World;

            var emission = pollen.emission;
            emission.rateOverTime = 3.5f;

            var shape = pollen.shape;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(18f, 2.8f, 18f);

            var colLife = pollen.colorOverLifetime;
            colLife.enabled = true;
            Gradient g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, 0.25f), new GradientAlphaKey(1f, 0.75f), new GradientAlphaKey(0f, 1f) }
            );
            colLife.color = g;

            ParticleSystemRenderer pRend = pollenGo.GetComponent<ParticleSystemRenderer>();
            pRend.sharedMaterial = pollenMat;
            pRend.shadowCastingMode = ShadowCastingMode.Off;
            pRend.receiveShadows = false;

            // Soft high-altitude wispy sky clouds
            GameObject cloudsGo = new GameObject("SkyCloudParticles");
            cloudsGo.transform.SetParent(atmoRoot.transform);
            cloudsGo.transform.position = new Vector3(0f, 56f, 35f);
            ParticleSystem clouds = cloudsGo.AddComponent<ParticleSystem>();
            var cMain = clouds.main;
            cMain.loop = true;
            cMain.prewarm = true;
            cMain.startLifetime = new ParticleSystem.MinMaxCurve(45f, 65f);
            cMain.startSpeed = new ParticleSystem.MinMaxCurve(0.35f, 0.65f);
            cMain.startSize = new ParticleSystem.MinMaxCurve(28f, 48f);
            cMain.startColor = new Color(1.0f, 1.0f, 1.0f, 0.62f);
            cMain.maxParticles = 18;
            cMain.simulationSpace = ParticleSystemSimulationSpace.World;

            var cEmission = clouds.emission;
            cEmission.rateOverTime = 0.40f;

            var cShape = clouds.shape;
            cShape.shapeType = ParticleSystemShapeType.Box;
            cShape.scale = new Vector3(180f, 12f, 160f);

            var cLife = clouds.colorOverLifetime;
            cLife.enabled = true;
            Gradient cg = new Gradient();
            cg.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(0.85f, 0.2f), new GradientAlphaKey(0.85f, 0.8f), new GradientAlphaKey(0f, 1f) }
            );
            cLife.color = cg;

            ParticleSystemRenderer cRend = cloudsGo.GetComponent<ParticleSystemRenderer>();
            cRend.sharedMaterial = cloudMat;
            cRend.shadowCastingMode = ShadowCastingMode.Off;
            cRend.receiveShadows = false;
        }

        // =====================================================================
        // Player Rig, Anchors & Study Systems
        // =====================================================================
        private static GameObject BuildStudyPlayerRig(
            Mesh leftHandMesh,
            Mesh rightHandMesh,
            Mesh torsoMesh,
            Material skinMat,
            Material clothMat,
            Material vignetteMat,
            out StudyEnvironmentRig rig,
            out PeripheralHeartbeatVignette peripheralVignette)
        {
            GameObject rigGo = new GameObject("StudyPlayerRig");
            rigGo.transform.position = Vector3.zero;
            rigGo.transform.rotation = Quaternion.identity;
            rig = rigGo.AddComponent<StudyEnvironmentRig>();

            GameObject trackingOrigin = new GameObject("TrackingOrigin");
            trackingOrigin.transform.SetParent(rigGo.transform);
            trackingOrigin.transform.localPosition = new Vector3(0f, 1.25f, 0f);

            GameObject camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            camGo.transform.SetParent(trackingOrigin.transform);
            camGo.transform.localPosition = Vector3.zero;
            camGo.transform.localRotation = Quaternion.identity;
            Camera cam = camGo.AddComponent<Camera>();
            cam.nearClipPlane = 0.05f;
            cam.farClipPlane = 260f;
            cam.fieldOfView = 62f;
            cam.clearFlags = CameraClearFlags.Skybox;
            camGo.AddComponent<AudioListener>();

            // Quest 3S Single-Pass Instanced Stereo optical peripheral heartbeat post-process
            PeripheralHeartbeatOpticalPass opticalPass = camGo.AddComponent<PeripheralHeartbeatOpticalPass>();
            opticalPass.effectMaterial = vignetteMat;
            opticalPass.enabled = false;

            GameObject vignetteGo = new GameObject("PeripheralHeartbeatVignette");
            vignetteGo.transform.SetParent(camGo.transform);
            vignetteGo.transform.localPosition = Vector3.zero;
            vignetteGo.transform.localRotation = Quaternion.identity;
            vignetteGo.transform.localScale = Vector3.one;
            peripheralVignette = vignetteGo.AddComponent<PeripheralHeartbeatVignette>();
            peripheralVignette.opticalPass = opticalPass;
            peripheralVignette.effectMaterial = vignetteMat;
            peripheralVignette.ApplyStyleAndIntensity(VisualPulseStyle.Hybrid_AB, VisualPulseIntensityPreset.Balanced);
            peripheralVignette.SetActiveImmediate(false);

            GameObject gazeRef = new GameObject("GazeForwardReference");
            gazeRef.transform.SetParent(trackingOrigin.transform);
            gazeRef.transform.localPosition = Vector3.zero;

            GameObject leftAnchor = new GameObject("LeftHandAnchor");
            leftAnchor.transform.SetParent(trackingOrigin.transform);
            leftAnchor.transform.localPosition = new Vector3(-0.23f, -0.46f, 0.34f);

            GameObject leftHandModel = new GameObject("StylizedLeftHand");
            leftHandModel.transform.SetParent(leftAnchor.transform);
            leftHandModel.transform.localPosition = Vector3.zero;
            leftHandModel.transform.localRotation = Quaternion.identity;
            leftHandModel.AddComponent<MeshFilter>().sharedMesh = leftHandMesh;
            MeshRenderer lMr = leftHandModel.AddComponent<MeshRenderer>();
            lMr.sharedMaterial = skinMat;
            lMr.shadowCastingMode = ShadowCastingMode.Off;

            GameObject rightAnchor = new GameObject("RightHandAnchor");
            rightAnchor.transform.SetParent(trackingOrigin.transform);
            rightAnchor.transform.localPosition = new Vector3(0.23f, -0.46f, 0.34f);

            GameObject rightHandModel = new GameObject("StylizedRightHand");
            rightHandModel.transform.SetParent(rightAnchor.transform);
            rightHandModel.transform.localPosition = Vector3.zero;
            rightHandModel.transform.localRotation = Quaternion.identity;
            rightHandModel.AddComponent<MeshFilter>().sharedMesh = rightHandMesh;
            MeshRenderer rMr = rightHandModel.AddComponent<MeshRenderer>();
            rMr.sharedMaterial = skinMat;
            rMr.shadowCastingMode = ShadowCastingMode.Off;

            GameObject fpBody = new GameObject("FirstPersonBody");
            fpBody.transform.SetParent(rigGo.transform);
            fpBody.transform.position = new Vector3(0f, 1.03f, -0.05f);
            fpBody.AddComponent<MeshFilter>().sharedMesh = torsoMesh;
            MeshRenderer bodyMr = fpBody.AddComponent<MeshRenderer>();
            bodyMr.sharedMaterial = clothMat;
            bodyMr.shadowCastingMode = ShadowCastingMode.Off;

            rig.trackingOrigin = trackingOrigin.transform;
            rig.headCamera = cam;
            rig.leftHandAnchor = leftAnchor.transform;
            rig.rightHandAnchor = rightAnchor.transform;
            rig.firstPersonBody = fpBody.transform;
            rig.gazeForwardReference = gazeRef.transform;

            return rigGo;
        }

        private static void BuildStudyAnchors(
            Material qPanelMat,
            Material qAccentMat,
            StudyEnvironmentRig envRig,
            GameObject envRoot,
            out InVRQuestionnaireDisplay questionnaireDisplay,
            out ControllerPointerTargetTask pointerTargetTask)
        {
            GameObject anchors = new GameObject("StudyAnchors");

            GameObject spawn = new GameObject("PlayerSpawnPoint");
            spawn.transform.SetParent(anchors.transform);
            spawn.transform.position = Vector3.zero;

            GameObject gazeZone = new GameObject("FutureTask_GazeZone");
            gazeZone.transform.SetParent(anchors.transform);
            gazeZone.transform.position = new Vector3(0f, 1.55f, 6.0f);
            StudyZoneGizmo gazeGizmo = gazeZone.AddComponent<StudyZoneGizmo>();
            gazeGizmo.zoneType = ZoneType.FutureGazeTaskArc;

            GameObject surveyAnchor = new GameObject("Questionnaire_UIAnchor");
            surveyAnchor.transform.SetParent(anchors.transform);
            surveyAnchor.transform.position = new Vector3(0f, 1.42f, 2.2f);
            surveyAnchor.transform.rotation = Quaternion.Euler(4f, 0f, 0f);
            StudyZoneGizmo surveyGizmo = surveyAnchor.AddComponent<StudyZoneGizmo>();
            surveyGizmo.zoneType = ZoneType.QuestionnairePanel;

            questionnaireDisplay = surveyAnchor.AddComponent<InVRQuestionnaireDisplay>();
            questionnaireDisplay.panelBackgroundMaterial = qPanelMat;
            questionnaireDisplay.panelAccentMaterial = qAccentMat;
            questionnaireDisplay.crispFontShader = Shader.Find("Custom/VRStudy/CrispFont");
            questionnaireDisplay.headCamera = envRig != null ? envRig.headCamera : null;
            questionnaireDisplay.rightHandAnchor = envRig != null ? envRig.rightHandAnchor : null;
            questionnaireDisplay.leftHandAnchor = envRig != null ? envRig.leftHandAnchor : null;
            questionnaireDisplay.environmentRoot = envRoot;
            surveyGizmo.questionnaireSize = questionnaireDisplay.panelSize;

            pointerTargetTask = gazeZone.AddComponent<ControllerPointerTargetTask>();
            pointerTargetTask.dwellDurationSec = 3.0f;
            pointerTargetTask.headCamera = envRig != null ? envRig.headCamera : null;
            pointerTargetTask.leftHandAnchor = envRig != null ? envRig.leftHandAnchor : null;
            pointerTargetTask.rightHandAnchor = envRig != null ? envRig.rightHandAnchor : null;
            pointerTargetTask.questionnaireDisplay = questionnaireDisplay;
            pointerTargetTask.zoneGizmo = gazeGizmo;
            pointerTargetTask.targetShader = Shader.Find("Sprites/Default");
        }

        private static void BuildStudySystems(
            StudyEnvironmentRig envRig,
            PeripheralHeartbeatVignette peripheralVignette,
            InVRQuestionnaireDisplay questionnaireDisplay,
            ControllerPointerTargetTask pointerTargetTask)
        {
            GameObject systems = new GameObject("StudySystems");

            if (envRig != null)
            {
                envRig.questionnaireDisplay = questionnaireDisplay;
            }

            GameObject receiverGo = new GameObject("PolarUDPReceiver");
            receiverGo.transform.SetParent(systems.transform);
            PolarUDPReceiver receiver = receiverGo.AddComponent<PolarUDPReceiver>();
            receiver.listenPort = 5005;
            receiver.manipulationMode = HeartRateManipulationMode.Real;
            receiver.manipulationPercentage = 0.20f;
            receiver.beatLockedInRealMode = true;
            receiver.predictiveRealMode = true;
            receiver.predictionLeadMs = 25f;

            GameObject feedbackGo = new GameObject("HeartbeatFeedbackController");
            feedbackGo.transform.SetParent(systems.transform);
            AudioSource hbAudio = feedbackGo.AddComponent<AudioSource>();
            hbAudio.playOnAwake = false;
            hbAudio.spatialBlend = 0f;
            HeartbeatAudioEngine audioEngine = feedbackGo.AddComponent<HeartbeatAudioEngine>();
            audioEngine.SelectProfile(HeartbeatAudioProfile.Organic_ElevenLabs);
            HeartbeatHapticEngine hapticEngine = feedbackGo.AddComponent<HeartbeatHapticEngine>();
            hapticEngine.handTarget = HapticHandTarget.BothHands;
            hapticEngine.ApplyIntensityPreset(HapticPulseIntensityPreset.Balanced);
            HeartbeatFeedbackController feedback = feedbackGo.AddComponent<HeartbeatFeedbackController>();
            feedback.activeModality = FeedbackModality.None_Baseline;
            feedback.activeSpeed = FeedbackSpeed.Real_Normal;
            feedback.fasterOffsetPercent = 0.20f;
            feedback.polarReceiver = receiver;
            feedback.heartbeatAudioSource = hbAudio;
            feedback.audioEngine = audioEngine;
            feedback.hapticEngine = hapticEngine;
            feedback.peripheralVignette = peripheralVignette;
            feedback.visualHeartRoot = null;
            feedback.visualHeartRenderer = null;
            feedback.useSimulatedFallbackWhenNoUDP = true;

            GameObject protocolGo = new GameObject("StudyProtocolConfig");
            protocolGo.transform.SetParent(systems.transform);
            StudyProtocolConfig protocol = protocolGo.AddComponent<StudyProtocolConfig>();
            protocol.feedbackController = feedback;
            protocol.environmentRig = envRig;
            protocol.baselineDurationSec = 30f;
            protocol.feedbackDurationSec = 180f;
            protocol.epochDurationSec = 30f;
            protocol.washoutDurationSec = 60f;
            protocol.showExperimenterOverlay = false;

            GameObject loggerGo = new GameObject("StudyDataLogger");
            loggerGo.transform.SetParent(systems.transform);
            StudyDataLogger dataLogger = loggerGo.AddComponent<StudyDataLogger>();
            dataLogger.saveInsideProjectInEditor = true;
            dataLogger.minValidNnFor30s = 15;
            dataLogger.minContactPct = 85f;
            dataLogger.artifactDeviationThreshold = 0.25f;

            if (pointerTargetTask != null)
            {
                pointerTargetTask.dataLogger = dataLogger;
            }

            GameObject sessionGo = new GameObject("StudySessionManager");
            sessionGo.transform.SetParent(systems.transform);
            StudySessionManager sessionManager = sessionGo.AddComponent<StudySessionManager>();
            sessionManager.protocolConfig = protocol;
            sessionManager.feedbackController = feedback;
            sessionManager.polarReceiver = receiver;
            sessionManager.environmentRig = envRig;
            sessionManager.dataLogger = dataLogger;
            sessionManager.questionnaireDisplay = questionnaireDisplay;
            sessionManager.pointerTargetTask = pointerTargetTask;
            sessionManager.runMode = StudyRunMode.AudioTestRun_Quick;
            sessionManager.participantId = "P01";
            sessionManager.autoAssignRowFromParticipantId = true;
            sessionManager.autoEnableSimFallbackInTestRun = true;
            sessionManager.fmsSafetyAbortThreshold = 12;
            sessionManager.showExperimenterConsole = false;
        }
    }
}
