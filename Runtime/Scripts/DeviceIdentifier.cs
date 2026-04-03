using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace SDK.AndroidInfo
{
    /// <summary>
    /// 设备标识符管理类
    /// 用于获取和管理设备唯一标识符，支持iOS Keychain持久化存储
    /// 用途：用户设备识别、数据分析、防作弊检测
    /// 数据仅用于改善用户体验，不会与第三方分享
    /// </summary>
    public static class DeviceIdentifier
    {
        // iOS存储相关的外部方法声明
#if !UNITY_EDITOR && UNITY_IOS
        [DllImport("__Internal")]
        private static extern IntPtr GetDeviceIdFromStorage(string key);
        
        [DllImport("__Internal")]
        private static extern void SaveDeviceIdToStorage(string key, string deviceId);
        
        [DllImport("__Internal")]
        private static extern bool DeleteDeviceIdFromStorage(string key);
        
        [DllImport("__Internal")]
        private static extern void FreeCString(IntPtr str);
#endif

        private static string sDeviceId = null;
        private static readonly object sLockObject = new object();
        private static bool sDeviceIdInitialized = false; // 标记是否已经初始化过设备ID

        /// <summary>
        /// 安全地从C字符串获取字符串并释放内存
        /// </summary>
        private static string GetStringFromCString(IntPtr cStringPtr)
        {
            if (cStringPtr == IntPtr.Zero)
            {
                return null;
            }

            try
            {
                string result = Marshal.PtrToStringAnsi(cStringPtr);
                return result;
            }
            finally
            {
#if !UNITY_EDITOR && UNITY_IOS
                // 确保释放C字符串内存
                FreeCString(cStringPtr);
#endif
            }
        }


        /// <summary>
        /// 获取设备唯一标识符
        /// 用途：用户设备识别、数据分析、防作弊检测
        /// 数据仅用于改善用户体验，不会与第三方分享
        /// iOS平台：使用Keychain存储，确保应用卸载重装后仍能保持一致性
        /// 其他平台：使用Unity提供的设备唯一标识符
        /// </summary>
        public static string DeviceId
        {
            get
            {
                if (!sDeviceIdInitialized)
                {
                    lock (sLockObject)
                    {
                        if (!sDeviceIdInitialized)
                        {
                            sDeviceId = GetDeviceId();
                            sDeviceIdInitialized = true; // 标记已初始化，无论成功失败都缓存结果
                        }
                    }
                }
                return sDeviceId;
            }
        }


        /// <summary>
        /// 获取当前应用的存储Key
        /// 格式：device_id_{包名}
        /// 用于区分不同应用的设备标识符存储
        /// </summary>
        public static string GetCurrentStorageKey()
        {
            return $"device_id_{Application.identifier}";
        }

        /// <summary>
        /// 获取设备标识符，使用包名区分不同app
        /// iOS平台：优先从Keychain获取，如果没有则使用SystemInfo.deviceUniqueIdentifier并保存
        /// 其他平台：直接使用SystemInfo.deviceUniqueIdentifier
        /// 确保同一设备始终返回相同的标识符
        /// </summary>
        private static string GetDeviceId()
        {
#if !UNITY_EDITOR && UNITY_IOS
            try
            {
                string storageKey = GetCurrentStorageKey();
                IntPtr deviceIdPtr = GetDeviceIdFromStorage(storageKey);
                string existingDeviceId = GetStringFromCString(deviceIdPtr);
                
                if (!string.IsNullOrEmpty(existingDeviceId))
                {
                    Debug.Log($"[DeviceIdentifier] 从存储获取设备ID: {existingDeviceId}");
                    return existingDeviceId;
                }
                
                // 存储中没有设备ID，使用SystemInfo.deviceUniqueIdentifier
                string newDeviceId = SystemInfo.deviceUniqueIdentifier;
                SaveDeviceIdToStorage(storageKey, newDeviceId);
                Debug.Log($"[DeviceIdentifier] 使用SystemInfo.deviceUniqueIdentifier并保存到存储: {newDeviceId}");
                
                return newDeviceId;
            }
            catch (Exception e)
            {
                Debug.LogError("获取设备标识符失败: " + e.Message);
                Debug.Log($"[DeviceIdentifier] 存储失败，直接使用SystemInfo.deviceUniqueIdentifier: {SystemInfo.deviceUniqueIdentifier}");
                return SystemInfo.deviceUniqueIdentifier;
            }
#else
            Debug.Log($"[DeviceIdentifier] 非iOS平台，直接使用SystemInfo.deviceUniqueIdentifier: {SystemInfo.deviceUniqueIdentifier}");
            return SystemInfo.deviceUniqueIdentifier;
#endif
        }


        /// <summary>
        /// 刷新当前应用的设备标识符（重新生成）
        /// 清除缓存的设备标识符，下次获取时会重新从存储中读取
        /// 注意：不会删除Keychain中存储的标识符，只是清除内存缓存
        /// </summary>
        public static void RefreshDeviceId()
        {
            lock (sLockObject)
            {
                sDeviceId = null;
                sDeviceIdInitialized = false; // 重置初始化标记
            }
        }

        /// <summary>
        /// 强制重新初始化设备标识符（用于调试或特殊情况）
        /// </summary>
        public static void ForceReinitialize()
        {
            lock (sLockObject)
            {
                sDeviceId = null;
                sDeviceIdInitialized = false;
                // 立即重新获取
                sDeviceId = GetDeviceId();
                sDeviceIdInitialized = true;
            }
        }

        /// <summary>
        /// 删除当前应用的设备标识符
        /// 从Keychain中删除存储的设备标识符，并清除内存缓存
        /// 下次获取时会重新生成新的设备标识符
        /// </summary>
        public static void DeleteDeviceId()
        {
#if !UNITY_EDITOR && UNITY_IOS
            try
            {
                string storageKey = GetCurrentStorageKey();
                DeleteDeviceIdFromStorage(storageKey);
            }
            catch (Exception e)
            {
                Debug.LogError("删除设备标识符失败: " + e.Message);
            }
#endif
            
            lock (sLockObject)
            {
                sDeviceId = null;
                sDeviceIdInitialized = false; // 重置初始化标记
            }
        }


        /// <summary>
        /// 检查存储中是否存在当前应用的设备标识符
        /// 仅检查Keychain中是否存储了设备标识符，不返回标识符内容
        /// 用于判断是否需要重新生成设备标识符
        /// </summary>
        public static bool HasDeviceIdInStorage()
        {
#if !UNITY_EDITOR && UNITY_IOS
            try
            {
                string storageKey = GetCurrentStorageKey();
                IntPtr deviceIdPtr = GetDeviceIdFromStorage(storageKey);
                string existingDeviceId = GetStringFromCString(deviceIdPtr);
                return !string.IsNullOrEmpty(existingDeviceId);
            }
            catch (Exception e)
            {
                Debug.LogError("检查设备标识符失败: " + e.Message);
                return false;
            }
#else
            return false;
#endif
        }
    }
}
