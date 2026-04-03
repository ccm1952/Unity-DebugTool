using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace Game
{
    public delegate void ActionRef<DebugMenu>(ref DebugMenu menu);
    public delegate void ActionRef<DebugMenu, InputField>(ref DebugMenu menu, ref InputField inputField);
    /// <summary>
    /// 20220810
    /// DeBug测试系统。
    /// 适用任何游戏。
    /// </summary>
    public static class DebugSet
    {
        public enum DebugMenuType
        {
            Text,
            Button,
            Switch,
            Input,
        }
        public class DebugMenu
        {
            public string Text;
            public object Value;
            public DebugMenuType Type;
            public ActionRef<DebugMenu> OnClick;
            public ActionRef<DebugMenu, InputField> OnClickInput;
            public string ID; // 可选, 用来区分不同的菜单
        }

        public static List<DebugMenu> MenuList = new List<DebugMenu>();
        public static Dictionary<string, DebugMenu> MenuDict = new Dictionary<string, DebugMenu>();
        private static DebugView _View = null;

        public static void RegistDebugMenu(DebugMenu[] menus, bool refresh = true)
        {
            for (var i = 0; i < menus.Length; i++)
            {
                var menu = menus[i];
                if (MenuDict.ContainsKey(menu.Text))
                {
                    Log("刷新Debug工具 key = " + menu.Text);
                    MenuDict[menu.Text] = menu;
                }
                else
                {
                    MenuDict.Add(menu.Text, menu);
                }
            }

            MenuList = MenuDict.Values.ToList();
            MenuList.Sort((a, b) =>
            {
                return string.Compare(a.Text, b.Text);
            });
            if (refresh)
            {
                RefreshView();
            }
        }

        public static void Log(params object[] o)
        {
            UnityEngine.Debug.Log(string.Join(" ", o));
        }
        public static void LogError(params object[] o)
        {
            UnityEngine.Debug.LogError(string.Join(" ", o));
        }


        #region Debug

        private static void InitDebugMenu()
        {
#if DEBUG
            if (_View == null)
            {
                GameObject instance = GameObject.Instantiate(Resources.Load<GameObject>("DebugPrefab/DebugViewCanvas"));
                instance.name = "DebugViewCanvas";
                _View = instance.GetComponent<DebugView>();
                _View.Init();
                GameObject.DontDestroyOnLoad(instance);
            }
#endif
        }

        private static void RefreshView()
        {
#if DEBUG
            if (_View == null) return;
            _View.InitialAllDebugButton(true);
#endif
        }

#if DEBUG
        /// <summary>
        /// 第一个场景加载之后调用
        /// </summary>
        [RuntimeInitializeOnLoadMethod]
        private static void OnRuntimeMethodLoad()
        {
            InitDebugMenu();
        }
#endif
        #endregion
    }
}