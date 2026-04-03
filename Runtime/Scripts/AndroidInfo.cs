using System.Collections.Generic;
using System.Net.NetworkInformation;
using UnityEngine;

namespace SDK.AndroidInfo
{
    /// <summary>
    /// Get Android information
    /// IOS can Use
    /// </summary>
    public class AndroidInfo
    {

        private static AndroidInfo instance = null;
        public static AndroidInfo Instance
        {
            get
            {
                if (instance == null)
                {
                    instance = new AndroidInfo();
                }
                return instance;
            }
        }
        private AndroidInfo()
        {
            InitPhoneModelData();
        }

        /// <summary>
        /// Got the phone's information
        /// </summary>
        public class PhoneModel
        {
            public string cid;      
            public string language; 
            public string locale;   
            public string androidid;
            public string googleAdid;
            public bool vpn;        //IS VPN

            public string ToJson()
            {
                return JsonUtility.ToJson(this);
            }

        }
        private PhoneModel phoneModel;

        private void InitPhoneModelData()
        {
            phoneModel = new PhoneModel();
            phoneModel.googleAdid = GetGoogleAdid();
            phoneModel.cid = GetCID();
            phoneModel.locale = System.Globalization.RegionInfo.CurrentRegion.Name.ToUpper();
            phoneModel.language = Application.systemLanguage.ToString();
            phoneModel.androidid = GetAndroidId();
            phoneModel.vpn = IsVpnConnected();
        }

        #region VPN

        public static bool IsVpnConnected()
        {
            bool isVpnConn = false;
            try
            {
                List<NetworkInterface> allNetworkInterfaces = new List<NetworkInterface>(NetworkInterface.GetAllNetworkInterfaces());
                // Check whether the interface name is tun0 or ppp0.
                foreach (NetworkInterface nif in allNetworkInterfaces)
                {
                    if (nif.Name.Equals("tun0") || nif.Name.Equals("ppp0"))
                    {
                        isVpnConn = true;
                        break;
                    }
                }
            }
            catch (System.Exception e)
            {
                Debug.LogError("Error checking VPN connection: " + e.Message);
            }

            return isVpnConn;
        }

        #endregion

        #region Androidid  GoogleID  CID

        /// <summary>
        /// 获取设备唯一标识符
        /// iOS平台：使用Keychain存储的设备标识符，确保应用卸载重装后仍能保持一致性
        /// 其他平台：使用Unity提供的设备唯一标识符
        /// 用途：用户设备识别、数据分析、防作弊检测
        /// 数据仅用于改善用户体验，不会与第三方分享
        /// </summary>
        private string GetCID()
        {
#if !UNITY_EDITOR && UNITY_IOS
            // iOS平台使用设备标识符，使用包名区分不同app
            return DeviceIdentifier.DeviceId;
#else
            // 其他平台使用原有方式
            string cid = SystemInfo.deviceUniqueIdentifier;
            return cid;
#endif
        }

        private static string GetAndroidId()
        {
            string androidId = AndroidGetAndroidId();
            if(string.IsNullOrEmpty(androidId)) androidId = SystemInfo.deviceUniqueIdentifier;
            return androidId;
        }

        private static string AndroidGetAndroidId()
        {
#if !UNITY_EDITOR && UNITY_ANDROID
            using (var unityPlayer = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
            {
                using (var currentActivity = unityPlayer.GetStatic<AndroidJavaObject>("currentActivity"))
                {
                    using (var contentResolver = currentActivity.Call<AndroidJavaObject>("getContentResolver"))
                    {
                        using (var secureSettings = new AndroidJavaObject("android/provider/Settings$Secure"))
                        {
                            string androidId = secureSettings.CallStatic<string>("getString", contentResolver, "android_id");
                            return androidId;
                        }
                    }
                }
            }
#endif
            return "";
        }

        private string GetGoogleAdid()
        {
            string advertisingId = SystemInfo.deviceUniqueIdentifier;
#if !UNITY_EDITOR && UNITY_ANDROID
            try
            {
                using (AndroidJavaClass jc = new AndroidJavaClass("com.unity3d.player.UnityPlayer"))
                {
                    using (AndroidJavaObject jo = jc.GetStatic<AndroidJavaObject>("currentActivity"))
                    {
                        using (AndroidJavaClass jc2 = new AndroidJavaClass("com.google.android.gms.ads.identifier.AdvertisingIdClient"))
                        {
                            using (AndroidJavaObject jo2 = jc2.CallStatic<AndroidJavaObject>("getAdvertisingIdInfo", jo))
                            {
                                if (jo2 != null)
                                {
                                    advertisingId = jo2.Call<string>("getId");
                                    if (!string.IsNullOrEmpty(advertisingId))
                                    {
                                        return advertisingId;
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
#endif
            return advertisingId;
        }

        #endregion

        #region Other

        public static string GetSystemLanguage()
        {
            string systemLanguage;

#if !UNITY_EDITOR && UNITY_ANDROID
            try
            {
                AndroidJavaClass localeClass = new AndroidJavaClass("java/util/Locale");
                AndroidJavaObject defaultLocale = localeClass.CallStatic<AndroidJavaObject>("getDefault");
                AndroidJavaObject usLocale = localeClass.GetStatic<AndroidJavaObject>("US");
                systemLanguage = defaultLocale.Call<string>("getDisplayLanguage", usLocale);
            }
            catch
            {
                systemLanguage = Application.systemLanguage.ToString();
            }
#else
            systemLanguage = Application.systemLanguage.ToString();
#endif
            return systemLanguage;
        }

        public static string GetLocale()
        {

#if !UNITY_EDITOR && UNITY_ANDROID
            try
            {
                AndroidJavaClass unityClass = new AndroidJavaClass("com.unity3d.player.UnityPlayer");
                AndroidJavaObject _unityContext = unityClass.GetStatic<AndroidJavaObject>("currentActivity");
                AndroidJavaObject locale = _unityContext.Call<AndroidJavaObject>("getResources").Call<AndroidJavaObject>("getConfiguration").Get<AndroidJavaObject>("locale");
                return locale.Call<string>("getCountry");
            }
            catch
            {
                return System.Globalization.RegionInfo.CurrentRegion.Name.ToUpper();
            }
#else
            return System.Globalization.RegionInfo.CurrentRegion.Name.ToUpper();
#endif


        }

#endregion

        public string Androidid
        {
            get
            {
                return phoneModel.androidid;
            }
        }
        public string GoogleID
        {
            get
            {
                return phoneModel.googleAdid;
            }
        }
        /// <summary>
        /// 获取设备唯一标识符
        /// 用于用户设备识别、数据分析、防作弊检测
        /// 数据仅用于改善用户体验，不会与第三方分享
        /// </summary>
        public string CID
        {
            get
            {
                return phoneModel.cid;
            }
        }
        public bool VPN
        {
            get
            {
                return phoneModel.vpn;
            }
        }
        public string Locale
        {
            get
            {
                return phoneModel.locale;
            }
        }
        public string Language
        {
            get
            {
                return phoneModel.language;
            }
        }


    }
}