using System.Collections.Generic;
using AdBuster;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem.UI;
using UnityEngine.SceneManagement;

namespace AdBuster.Editor
{
    public static class AdBusterSetup
    {
        private const string ScenePath = "Assets/AdBuster/Scenes/AdBuster.unity";
        private const string RegularFontPath = "Assets/AdBuster/Fonts/MPLUS1p-Regular.ttf";
        private const string BoldFontPath = "Assets/AdBuster/Fonts/MPLUS1p-Bold.ttf";

        [MenuItem("AdBuster/Setup Scene")]
        public static void SetupScene()
        {
            EnsureFolder("Assets/AdBuster");
            EnsureFolder("Assets/AdBuster/Scenes");
            var regularFont = AssetDatabase.LoadAssetAtPath<Font>(RegularFontPath);
            var boldFont = AssetDatabase.LoadAssetAtPath<Font>(BoldFontPath);
            if (regularFont == null || boldFont == null)
            {
                Debug.LogError("M PLUS 1p font assets were not found. Check Assets/AdBuster/Fonts.");
                return;
            }
            var scene = EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            AdBusterGame.EnsureMainCamera();
            var game = new GameObject("AdBuster Game");
            var controller = game.AddComponent<AdBusterGame>();
            controller.ConfigureFonts(regularFont,boldFont);

            var eventSystem = new GameObject("EventSystem", typeof(EventSystem));
            var inputModule = eventSystem.AddComponent<InputSystemUIInputModule>();
            inputModule.AssignDefaultActions();

            EditorSceneManager.SaveScene(scene, ScenePath);
            var scenes = new List<EditorBuildSettingsScene> { new EditorBuildSettingsScene(ScenePath, true) };
            foreach (var existing in EditorBuildSettings.scenes)
            {
                if (existing.path != ScenePath) scenes.Add(existing);
            }
            EditorBuildSettings.scenes = scenes.ToArray();
            AssetDatabase.Refresh();
            Debug.Log("AdBuster scene created and placed first in Build Settings.");
        }

        private static void EnsureFolder(string path)
        {
            if (AssetDatabase.IsValidFolder(path)) return;
            var parent = System.IO.Path.GetDirectoryName(path).Replace('\\', '/');
            var name = System.IO.Path.GetFileName(path);
            AssetDatabase.CreateFolder(parent, name);
        }
    }
}
