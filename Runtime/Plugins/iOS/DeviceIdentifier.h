//
//  DeviceIdentifier.h
//
//  Created for iOS Device Identifier management
//  用于设备标识符的iOS Keychain存储管理
//  用途：用户设备识别、数据分析、防作弊检测
//  数据仅用于改善用户体验，不会与第三方分享
//

#ifndef DeviceIdentifier_h
#define DeviceIdentifier_h

#ifdef __cplusplus
extern "C" {
#endif

/// 从存储获取设备标识符
/// @param key 存储键值，格式：device_id_{包名}
/// @return 设备标识符字符串，需要调用FreeCString释放内存
/// @note 如果存储中没有标识符，返回NULL
const char* GetDeviceIdFromStorage(const char* key);

/// 保存设备标识符到存储
/// @param key 存储键值，格式：device_id_{包名}
/// @param deviceId 设备标识符字符串
/// @note 会先删除已存在的标识符，然后保存新的
void SaveDeviceIdToStorage(const char* key, const char* deviceId);

/// 从存储删除设备标识符
/// @param key 存储键值，格式：device_id_{包名}
/// @return 删除是否成功
/// @note 如果标识符不存在，也返回成功
bool DeleteDeviceIdFromStorage(const char* key);

/// 释放C字符串内存
/// @param str 需要释放的C字符串指针
/// @note 用于释放GetDeviceIdFromStorage返回的字符串内存
void FreeCString(const char* str);

#ifdef __cplusplus
}
#endif

#endif /* DeviceIdentifier_h */
