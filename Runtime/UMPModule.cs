// 该文件由Cursor 自动生成
using System;
using UnityEngine;

namespace SDK.UMP
{
    /// <summary>
    /// UMP 同意状态枚举
    /// </summary>
    public enum EConsentStatus
    {
        /// <summary>
        /// 未知状态
        /// </summary>
        Unknown = 0,
        /// <summary>
        /// 不需要同意
        /// </summary>
        NotRequired = 1,
        /// <summary>
        /// 需要同意
        /// </summary>
        Required = 2,
        /// <summary>
        /// 已获得同意
        /// </summary>
        Obtained = 3
    }

    /// <summary>
    /// 调试地理位置枚举
    /// </summary>
    public enum EDebugGeography
    {
        /// <summary>
        /// 禁用调试地理位置
        /// </summary>
        Disabled = 0,
        /// <summary>
        /// 模拟EEA区域
        /// </summary>
        EEA = 1,
        /// <summary>
        /// 模拟非EEA区域
        /// </summary>
        NotEEA = 2
    }

    /// <summary>
    /// Google UMP (User Messaging Platform) 模块
    /// 用于处理用户隐私同意相关功能
    /// </summary>
    public class UMPModule : MonoBehaviour
    {
        #region 常量
        private const string JavaClassName = "com.google.ump.GoogleUMPManager";
        private const string CallbackReceiverName = "UMPCallbackReceiver";
        #endregion

        #region 私有字段
        private static UMPModule instance;
        private static GameObject callbackReceiver;
        private bool isInitialized = false;

#if UNITY_ANDROID && !UNITY_EDITOR
        private AndroidJavaObject umpManager;
#endif
        #endregion

        #region 事件
        /// <summary>
        /// UMP初始化成功事件
        /// </summary>
        public event Action InitializeSuccessEvent;
        
        /// <summary>
        /// UMP初始化失败事件
        /// </summary>
        public event Action<string> InitializeFailedEvent;
        
        /// <summary>
        /// 用户同意信息更新成功事件
        /// </summary>
        public event Action ConsentInfoUpdateSuccessEvent;
        
        /// <summary>
        /// 用户同意信息更新失败事件
        /// </summary>
        public event Action<string> ConsentInfoUpdateFailedEvent;
        
        /// <summary>
        /// 同意表单关闭事件
        /// </summary>
        public event Action ConsentFormDismissedEvent;
        
        /// <summary>
        /// 同意表单关闭出错事件
        /// </summary>
        public event Action<string> ConsentFormDismissedWithErrorEvent;
        
        /// <summary>
        /// 隐私选项表单关闭事件
        /// </summary>
        public event Action PrivacyOptionsFormDismissedEvent;
        
        /// <summary>
        /// 隐私选项表单关闭出错事件
        /// </summary>
        public event Action<string> PrivacyOptionsFormDismissedWithErrorEvent;
        
        /// <summary>
        /// 同意信息重置事件
        /// </summary>
        public event Action ConsentInfoResetEvent;
        
        /// <summary>
        /// UMP错误事件
        /// </summary>
        public event Action<string> UMPErrorEvent;
        #endregion

        #region 公共属性
        /// <summary>
        /// 获取单例实例
        /// </summary>
        public static UMPModule Instance
        {
            get
            {
                if (instance == null)
                {
                    // 创建回调接收器GameObject
                    callbackReceiver = new GameObject(CallbackReceiverName);
                    instance = callbackReceiver.AddComponent<UMPModule>();
                    DontDestroyOnLoad(callbackReceiver);
                }
                return instance;
            }
        }

        /// <summary>
        /// 是否已初始化
        /// </summary>
        public bool IsInitialized => isInitialized;
        #endregion

        #region Unity生命周期
        private void Awake()
        {
            if (instance != null && instance != this)
            {
                Destroy(gameObject);
                return;
            }
            instance = this;
        }

        private void OnDestroy()
        {
            if (instance == this)
            {
                instance = null;
            }
        }
        #endregion

        #region 公共方法

        /// <summary>
        /// 初始化UMP流程, 默认UMP初始化、调起表单、结果回调。
        /// </summary>
        /// <param name="callback"></param>
        /// <param name="testDeviceId">测试设备ID (可选), android id  = SystemInfo.deviceUniqueIdentifier</param>
        public void InitializeAuto(Action<bool> callback, string testDeviceId = "")
        {
            // 初始化 UMP
            UMPModule.Instance.InitializeSuccessEvent += () => {
                Debug.Log("UMP 初始化成功");
                // 请求更新同意信息
                UMPModule.Instance.RequestConsentInfoUpdate();
            };

            UMPModule.Instance.ConsentInfoUpdateSuccessEvent += () => {
                // 显示同意表单（如果需要）
                UMPModule.Instance.LoadAndShowConsentFormIfRequired();
            };

            UMPModule.Instance.ConsentFormDismissedEvent += () => {
                // 检查是否可以请求广告
                if (UMPModule.Instance.CanRequestAds())
                {
                    Debug.Log("ump CanRequestAds  true。可以请求广告");
                    callback?.Invoke(true);
                }
                else
                {
                    callback?.Invoke(false);
                }
            };
            Initialize(testDeviceId);
        }
        
        /// <summary>
        /// 初始化UMP,需自定义各阶段委托。
        /// </summary>
        /// <param name="testDeviceId">测试设备ID (可选)</param>
        public void Initialize(string testDeviceId = "")
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            try
            {
                using (AndroidJavaClass javaClass = new AndroidJavaClass(JavaClassName))
                {
                    umpManager = javaClass.CallStatic<AndroidJavaObject>("getInstance");
                    if (umpManager != null)
                    {
                        umpManager.Call("initialize", testDeviceId ?? "");
                        Debug.Log("[UMPModule] 正在初始化UMP...");
                    }
                    else
                    {
                        Debug.LogError("[UMPModule] 无法获取UMP管理器实例");
                        InitializeFailedEvent?.Invoke("无法获取UMP管理器实例");
                    }
                }
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 初始化UMP异常: " + e.Message);
                InitializeFailedEvent?.Invoke(e.Message);
            }
#else
            Debug.LogWarning("[UMPModule] UMP仅在Android平台上可用");
            isInitialized = true;
            InitializeSuccessEvent?.Invoke();
#endif
        }

        /// <summary>
        /// 请求更新用户同意信息
        /// </summary>
        public void RequestConsentInfoUpdate()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!CheckInitialized()) return;

            try
            {
                umpManager.Call("requestConsentInfoUpdate");
                Debug.Log("[UMPModule] 正在请求更新用户同意信息...");
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 请求更新用户同意信息异常: " +  e.Message);
                ConsentInfoUpdateFailedEvent?.Invoke(e.Message);
            }
#else
            Debug.LogError("[UMPModule] UMP仅在Android平台上可用");
            ConsentInfoUpdateSuccessEvent?.Invoke();
#endif
        }

        /// <summary>
        /// 加载并显示同意表单 (如果需要)
        /// </summary>
        public void LoadAndShowConsentFormIfRequired()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!CheckInitialized()) return;

            try
            {
                umpManager.Call("loadAndShowConsentFormIfRequired");
                Debug.Log("[UMPModule] 正在加载并显示同意表单...");
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 加载并显示同意表单异常: " +  e.Message);
                ConsentFormDismissedWithErrorEvent?.Invoke(e.Message);
            }
#else
            Debug.LogError("[UMPModule] UMP仅在Android平台上可用");
            ConsentFormDismissedEvent?.Invoke();
#endif
        }

        /// <summary>
        /// 检查是否需要隐私选项入口
        /// </summary>
        /// <returns>是否需要隐私选项</returns>
        public bool IsPrivacyOptionsRequired()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!CheckInitialized()) return false;

            try
            {
                return umpManager.Call<bool>("isPrivacyOptionsRequired");
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 检查隐私选项是否需要时异常: " +  e.Message);
                return false;
            }
#else
            Debug.LogError("[UMPModule] UMP仅在Android平台上可用");
            return false;
#endif
        }

        /// <summary>
        /// 显示隐私选项表单
        /// </summary>
        public void ShowPrivacyOptionsForm()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!CheckInitialized()) return;

            try
            {
                umpManager.Call("showPrivacyOptionsForm");
                Debug.Log("[UMPModule] 正在显示隐私选项表单...");
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 显示隐私选项表单异常: " +  e.Message);
                PrivacyOptionsFormDismissedWithErrorEvent?.Invoke(e.Message);
            }
#else
            Debug.LogError("[UMPModule] UMP仅在Android平台上可用");
            PrivacyOptionsFormDismissedEvent?.Invoke();
#endif
        }

        /// <summary>
        /// 检查是否可以请求广告
        /// </summary>
        /// <returns>是否可以请求广告</returns>
        public bool CanRequestAds()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!CheckInitialized()) return false;

            try
            {
                return umpManager.Call<bool>("canRequestAds");
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 检查是否可以请求广告时异常: " +  e.Message);
                return false;
            }
#else
            Debug.LogError("[UMPModule] UMP仅在Android平台上可用");
            return true;
#endif
        }

        /// <summary>
        /// 获取同意状态
        /// </summary>
        /// <returns>同意状态</returns>
        public EConsentStatus GetConsentStatus()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (!CheckInitialized()) return EConsentStatus.Unknown;

            try
            {
                int status = umpManager.Call<int>("getConsentStatus");
                return (EConsentStatus)status;
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 获取同意状态时异常: " +  e.Message);
                return EConsentStatus.Unknown;
            }
#else
            Debug.LogError("[UMPModule] UMP仅在Android平台上可用");
            return EConsentStatus.NotRequired;
#endif
        }

        /// <summary>
        /// [仅DEBUG] 请求更新用户同意信息 (带调试设置)
        /// </summary>
        /// <param name="testDeviceId">测试设备哈希ID</param>
        /// <param name="debugGeography">调试地理位置</param>
        public void RequestConsentInfoUpdateWithDebugSettings(string testDeviceId, EDebugGeography debugGeography)
        {
#if DEBUG && UNITY_ANDROID && !UNITY_EDITOR
            if (!CheckInitialized()) return;

            try
            {
                umpManager.Call("requestConsentInfoUpdateWithDebugSettings", testDeviceId ?? "", (int)debugGeography);
                Debug.Log("[UMPModule] 正在请求更新用户同意信息 (调试模式)...");
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 请求更新用户同意信息异常 (调试模式): " +  e.Message);
                ConsentInfoUpdateFailedEvent?.Invoke(e.Message);
            }
#else
            Debug.LogError("[UMPModule] UMP仅在Android平台上可用");
            ConsentInfoUpdateSuccessEvent?.Invoke();
#endif
        }

        /// <summary>
        /// [仅DEBUG] 重置同意信息 (仅用于测试)
        /// </summary>
        public void Reset()
        {
#if DEBUG && UNITY_ANDROID && !UNITY_EDITOR
            if (!CheckInitialized()) return;

            try
            {
                umpManager.Call("reset");
                Debug.Log("[UMPModule] 正在重置同意信息...");
            }
            catch (Exception e)
            {
                Debug.LogError("[UMPModule] 重置同意信息时异常: " +  e.Message);
            }
#else
            Debug.LogError("[UMPModule] UMP仅在Android平台上可用");
            ConsentInfoResetEvent?.Invoke();
#endif
        }
        #endregion

        #region Java回调方法 (由Java层通过UnitySendMessage调用)
        /// <summary>
        /// UMP初始化成功回调 (由Java层调用)
        /// </summary>
        public void OnUMPInitializeSuccess(string message)
        {
            isInitialized = true;
            Debug.Log("[UMPModule] UMP初始化成功");
            InitializeSuccessEvent?.Invoke();
        }

        /// <summary>
        /// UMP初始化失败回调 (由Java层调用)
        /// </summary>
        public void OnUMPInitializeFailed(string message)
        {
            Debug.LogError("[UMPModule] UMP初始化失败: "+ message);
            InitializeFailedEvent?.Invoke(message);
        }

        /// <summary>
        /// 用户同意信息更新成功回调 (由Java层调用)
        /// </summary>
        public void OnConsentInfoUpdateSuccess(string message)
        {
            Debug.Log("[UMPModule] 用户同意信息更新成功");
            ConsentInfoUpdateSuccessEvent?.Invoke();
        }

        /// <summary>
        /// 用户同意信息更新失败回调 (由Java层调用)
        /// </summary>
        public void OnConsentInfoUpdateFailed(string message)
        {
            Debug.LogError("[UMPModule] 用户同意信息更新失败: "+ message);
            ConsentInfoUpdateFailedEvent?.Invoke(message);
        }

        /// <summary>
        /// 同意表单关闭回调 (由Java层调用)
        /// </summary>
        public void OnConsentFormDismissed(string message)
        {
            Debug.Log("[UMPModule] 同意表单已关闭");
            ConsentFormDismissedEvent?.Invoke();
        }

        /// <summary>
        /// 同意表单关闭出错回调 (由Java层调用)
        /// </summary>
        public void OnConsentFormDismissedWithError(string message)
        {
            Debug.LogError("[UMPModule] 同意表单关闭时出错: "+ message);
            ConsentFormDismissedWithErrorEvent?.Invoke(message);
        }

        /// <summary>
        /// 隐私选项表单关闭回调 (由Java层调用)
        /// </summary>
        public void OnPrivacyOptionsFormDismissed(string message)
        {
            Debug.Log("[UMPModule] 隐私选项表单已关闭");
            PrivacyOptionsFormDismissedEvent?.Invoke();
        }

        /// <summary>
        /// 隐私选项表单关闭出错回调 (由Java层调用)
        /// </summary>
        public void OnPrivacyOptionsFormDismissedWithError(string message)
        {
            Debug.LogError("[UMPModule] 隐私选项表单关闭时出错: "+ message);
            PrivacyOptionsFormDismissedWithErrorEvent?.Invoke(message);
        }

        /// <summary>
        /// 同意信息重置回调 (由Java层调用)
        /// </summary>
        public void OnConsentInfoReset(string message)
        {
            Debug.Log("[UMPModule] 同意信息已重置");
            ConsentInfoResetEvent?.Invoke();
        }

        /// <summary>
        /// UMP错误回调 (由Java层调用)
        /// </summary>
        public void OnUMPError(string message)
        {
            Debug.LogError("[UMPModule] UMP错误: "+ message);
            UMPErrorEvent?.Invoke(message);
        }
        #endregion

        #region 私有方法
        /// <summary>
        /// 检查是否已初始化
        /// </summary>
        private bool CheckInitialized()
        {
#if UNITY_ANDROID && !UNITY_EDITOR
            if (umpManager == null)
            {
                Debug.LogError("[UMPModule] UMP尚未初始化，请先调用Initialize()");
                UMPErrorEvent?.Invoke("UMP尚未初始化");
                return false;
            }
            return true;
#else
            return true;
#endif
        }
        #endregion
    }
}
