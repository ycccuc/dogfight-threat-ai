using System;
using DogfightThreatAI.Gameplay;
using DogfightThreatAI.Gameplay.Config;
using DogfightThreatAI.Gameplay.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace DogfightThreatAI.Editor
{
    // 编辑时把同一个地图资产接到各个组件。运行时模拟不依赖地图渲染器。
    public static class BattleMapBindings
    {
        [MenuItem("Tools/Dogfight Threat AI/同步当前战斗场景的地图引用")]
        public static void BindActiveScene()
        {
            var scene = SceneManager.GetActiveScene();
            BattleMapView view = null;
            foreach (var root in scene.GetRootGameObjects())
            {
                foreach (var candidate in root.GetComponentsInChildren<BattleMapView>(true))
                {
                    if (view != null)
                    {
                        throw new InvalidOperationException("每个战斗场景只能绑定一张地图。");
                    }
                    view = candidate;
                }
            }
            if (view == null || view.Map == null)
            {
                throw new InvalidOperationException("请先指定场景 BattleMapView 的地图资产。");
            }
            foreach (var root in scene.GetRootGameObjects())
            {
                Bind<PlayerController>(root, view.Map);
                Bind<GridDebugView>(root, view.Map);
                Bind<NetworkBattleMatch>(root, view.Map);
            }
        }

        static void Bind<T>(GameObject root, BattleMapData map) where T : Component
        {
            foreach (var component in root.GetComponentsInChildren<T>(true))
            {
                var settings = new SerializedObject(component);
                settings.FindProperty("battleMap").objectReferenceValue = map;
                settings.ApplyModifiedProperties();
            }
        }
    }
}
