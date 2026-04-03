// 该文件由Cursor 自动生成
package com.google.ump;

import android.app.Activity;
import android.util.Log;

import com.google.android.ump.ConsentDebugSettings;
import com.google.android.ump.ConsentForm;
import com.google.android.ump.ConsentInformation;
import com.google.android.ump.ConsentRequestParameters;
import com.google.android.ump.FormError;
import com.google.android.ump.UserMessagingPlatform;

import com.unity3d.player.UnityPlayer;

/**
 * Google UMP 管理类
 * 用于处理用户隐私同意相关功能
 */
public class GoogleUMPManager {
    
    // ==================== 常量 ====================
    private static final String TAG = "GoogleUMPManager";
    private static final String UNITY_CALLBACK_OBJECT = "UMPCallbackReceiver";
    
    // ==================== 私有字段 ====================
    private static GoogleUMPManager instance;
    private ConsentInformation consentInformation;
    private Activity currentActivity;
    private boolean isInitialized = false;
    
    // ==================== 单例 ====================
    /**
     * 获取单例实例
     */
    public static GoogleUMPManager getInstance() {
        if (instance == null) {
            instance = new GoogleUMPManager();
        }
        return instance;
    }
    
    private GoogleUMPManager() {
        // 私有构造函数
    }
    
    // ==================== 公共方法 ====================
    /**
     * 初始化 UMP
     * @param testDeviceId 测试设备ID (可选，用于调试)
     */
    public void initialize(final String testDeviceId) {
        currentActivity = UnityPlayer.currentActivity;
        
        if (currentActivity == null) {
            Log.e(TAG, "初始化失败：无法获取当前Activity");
            sendCallbackToUnity("OnUMPInitializeFailed", "无法获取当前Activity");
            return;
        }
        
        currentActivity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    consentInformation = UserMessagingPlatform.getConsentInformation(currentActivity);
                    isInitialized = true;
                    Log.i(TAG, "UMP 初始化成功");
                    sendCallbackToUnity("OnUMPInitializeSuccess", "");
                } catch (Exception e) {
                    Log.e(TAG, "UMP 初始化异常: " + e.getMessage());
                    sendCallbackToUnity("OnUMPInitializeFailed", e.getMessage());
                }
            }
        });
    }
    
    /**
     * 请求更新用户同意信息
     */
    public void requestConsentInfoUpdate() {
        if (!checkInitialized()) return;
        
        currentActivity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    ConsentRequestParameters params = new ConsentRequestParameters.Builder()
                            .setTagForUnderAgeOfConsent(false)
                            .build();
                    
                    consentInformation.requestConsentInfoUpdate(
                            currentActivity,
                            params,
                            new ConsentInformation.OnConsentInfoUpdateSuccessListener() {
                                @Override
                                public void onConsentInfoUpdateSuccess() {
                                    Log.i(TAG, "用户同意信息更新成功");
                                    sendCallbackToUnity("OnConsentInfoUpdateSuccess", "");
                                }
                            },
                            new ConsentInformation.OnConsentInfoUpdateFailureListener() {
                                @Override
                                public void onConsentInfoUpdateFailure(FormError formError) {
                                    String errorMsg = formError != null ? formError.getMessage() : "未知错误";
                                    Log.e(TAG, "用户同意信息更新失败: " + errorMsg);
                                    sendCallbackToUnity("OnConsentInfoUpdateFailed", errorMsg);
                                }
                            }
                    );
                } catch (Exception e) {
                    Log.e(TAG, "请求更新用户同意信息异常: " + e.getMessage());
                    sendCallbackToUnity("OnConsentInfoUpdateFailed", e.getMessage());
                }
            }
        });
    }
    
    /**
     * 请求更新用户同意信息 (带调试设置)
     * @param testDeviceId 测试设备哈希ID
     * @param debugGeography 调试地理位置 (0: 禁用, 1: EEA, 2: 非EEA)
     */
    public void requestConsentInfoUpdateWithDebugSettings(final String testDeviceId, final int debugGeography) {
        if (!checkInitialized()) return;
        
        currentActivity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    ConsentDebugSettings.Builder debugSettingsBuilder = new ConsentDebugSettings.Builder(currentActivity);
                    
                    // 添加测试设备ID
                    if (testDeviceId != null && !testDeviceId.isEmpty()) {
                        debugSettingsBuilder.addTestDeviceHashedId(testDeviceId);
                    }
                    
                    // 设置调试地理位置
                    switch (debugGeography) {
                        case 1:
                            debugSettingsBuilder.setDebugGeography(ConsentDebugSettings.DebugGeography.DEBUG_GEOGRAPHY_EEA);
                            break;
                        case 2:
                            debugSettingsBuilder.setDebugGeography(ConsentDebugSettings.DebugGeography.DEBUG_GEOGRAPHY_NOT_EEA);
                            break;
                        default:
                            debugSettingsBuilder.setDebugGeography(ConsentDebugSettings.DebugGeography.DEBUG_GEOGRAPHY_DISABLED);
                            break;
                    }
                    
                    ConsentDebugSettings debugSettings = debugSettingsBuilder.build();
                    
                    ConsentRequestParameters params = new ConsentRequestParameters.Builder()
                            .setTagForUnderAgeOfConsent(false)
                            .setConsentDebugSettings(debugSettings)
                            .build();
                    
                    consentInformation.requestConsentInfoUpdate(
                            currentActivity,
                            params,
                            new ConsentInformation.OnConsentInfoUpdateSuccessListener() {
                                @Override
                                public void onConsentInfoUpdateSuccess() {
                                    Log.i(TAG, "用户同意信息更新成功 (调试模式)");
                                    sendCallbackToUnity("OnConsentInfoUpdateSuccess", "");
                                }
                            },
                            new ConsentInformation.OnConsentInfoUpdateFailureListener() {
                                @Override
                                public void onConsentInfoUpdateFailure(FormError formError) {
                                    String errorMsg = formError != null ? formError.getMessage() : "未知错误";
                                    Log.e(TAG, "用户同意信息更新失败 (调试模式): " + errorMsg);
                                    sendCallbackToUnity("OnConsentInfoUpdateFailed", errorMsg);
                                }
                            }
                    );
                } catch (Exception e) {
                    Log.e(TAG, "请求更新用户同意信息异常 (调试模式): " + e.getMessage());
                    sendCallbackToUnity("OnConsentInfoUpdateFailed", e.getMessage());
                }
            }
        });
    }
    
    /**
     * 加载并显示同意表单 (如果需要)
     */
    public void loadAndShowConsentFormIfRequired() {
        if (!checkInitialized()) return;
        
        currentActivity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    UserMessagingPlatform.loadAndShowConsentFormIfRequired(
                            currentActivity,
                            new ConsentForm.OnConsentFormDismissedListener() {
                                @Override
                                public void onConsentFormDismissed(FormError formError) {
                                    if (formError != null) {
                                        Log.e(TAG, "同意表单关闭时出错: " + formError.getMessage());
                                        sendCallbackToUnity("OnConsentFormDismissedWithError", formError.getMessage());
                                    } else {
                                        Log.i(TAG, "同意表单已关闭");
                                        sendCallbackToUnity("OnConsentFormDismissed", "");
                                    }
                                }
                            }
                    );
                } catch (Exception e) {
                    Log.e(TAG, "加载并显示同意表单异常: " + e.getMessage());
                    sendCallbackToUnity("OnConsentFormDismissedWithError", e.getMessage());
                }
            }
        });
    }
    
    /**
     * 检查是否需要隐私选项入口
     * @return 是否需要隐私选项
     */
    public boolean isPrivacyOptionsRequired() {
        if (!checkInitialized()) return false;
        
        try {
            ConsentInformation.PrivacyOptionsRequirementStatus status = consentInformation.getPrivacyOptionsRequirementStatus();
            return status == ConsentInformation.PrivacyOptionsRequirementStatus.REQUIRED;
        } catch (Exception e) {
            Log.e(TAG, "检查隐私选项是否需要时异常: " + e.getMessage());
            return false;
        }
    }
    
    /**
     * 显示隐私选项表单
     */
    public void showPrivacyOptionsForm() {
        if (!checkInitialized()) return;
        
        currentActivity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    UserMessagingPlatform.showPrivacyOptionsForm(
                            currentActivity,
                            new ConsentForm.OnConsentFormDismissedListener() {
                                @Override
                                public void onConsentFormDismissed(FormError formError) {
                                    if (formError != null) {
                                        Log.e(TAG, "隐私选项表单关闭时出错: " + formError.getMessage());
                                        sendCallbackToUnity("OnPrivacyOptionsFormDismissedWithError", formError.getMessage());
                                    } else {
                                        Log.i(TAG, "隐私选项表单已关闭");
                                        sendCallbackToUnity("OnPrivacyOptionsFormDismissed", "");
                                    }
                                }
                            }
                    );
                } catch (Exception e) {
                    Log.e(TAG, "显示隐私选项表单异常: " + e.getMessage());
                    sendCallbackToUnity("OnPrivacyOptionsFormDismissedWithError", e.getMessage());
                }
            }
        });
    }
    
    /**
     * 检查是否可以请求广告
     * @return 是否可以请求广告
     */
    public boolean canRequestAds() {
        if (!checkInitialized()) return false;
        
        try {
            return consentInformation.canRequestAds();
        } catch (Exception e) {
            Log.e(TAG, "检查是否可以请求广告时异常: " + e.getMessage());
            return false;
        }
    }
    
    /**
     * 获取同意状态
     * @return 同意状态 (0: UNKNOWN, 1: NOT_REQUIRED, 2: REQUIRED, 3: OBTAINED)
     */
    public int getConsentStatus() {
        if (!checkInitialized()) return 0;
        
        try {
            return consentInformation.getConsentStatus();
        } catch (Exception e) {
            Log.e(TAG, "获取同意状态时异常: " + e.getMessage());
            return 0;
        }
    }
    
    /**
     * 重置同意信息 (仅用于测试)
     */
    public void reset() {
        if (!checkInitialized()) return;
        
        currentActivity.runOnUiThread(new Runnable() {
            @Override
            public void run() {
                try {
                    consentInformation.reset();
                    Log.i(TAG, "同意信息已重置");
                    sendCallbackToUnity("OnConsentInfoReset", "");
                } catch (Exception e) {
                    Log.e(TAG, "重置同意信息时异常: " + e.getMessage());
                }
            }
        });
    }
    
    // ==================== 私有方法 ====================
    /**
     * 检查是否已初始化
     */
    private boolean checkInitialized() {
        if (!isInitialized || consentInformation == null) {
            Log.e(TAG, "UMP 尚未初始化，请先调用 initialize()");
            sendCallbackToUnity("OnUMPError", "UMP 尚未初始化");
            return false;
        }
        return true;
    }
    
    /**
     * 发送回调到Unity
     * @param methodName Unity中的回调方法名
     * @param message 回调消息
     */
    private void sendCallbackToUnity(String methodName, String message) {
        try {
            UnityPlayer.UnitySendMessage(UNITY_CALLBACK_OBJECT, methodName, message != null ? message : "");
        } catch (Exception e) {
            Log.e(TAG, "发送Unity回调失败: " + e.getMessage());
        }
    }
}
