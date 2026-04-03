//
//  DeviceIdentifier.m
//  KKXXSDK
//
//  Created for iOS Device Identifier management
//  用于设备标识符的iOS Keychain存储管理
//  用途：用户设备识别、数据分析、防作弊检测
//  数据仅用于改善用户体验，不会与第三方分享
//

#import "DeviceIdentifier.h"
#import <Security/Security.h>
#import <Foundation/Foundation.h>

// 存储服务标识，用于区分不同应用的Keychain存储
static NSString* const kStorageService = @"com.kkxx.device";

/// 从存储获取设备标识符
/// 从iOS Keychain中获取设备标识符
/// @param key 存储键值，格式：device_id_{包名}
/// @return 设备标识符字符串，需要调用FreeCString释放内存
const char* GetDeviceIdFromStorage(const char* key) {
    if (key == NULL) {
        NSLog(@"[DeviceIdentifier] 获取设备标识符失败: key为空");
        return NULL;
    }
    
    NSString* keyString = [NSString stringWithUTF8String:key];
    if (keyString == nil) {
        NSLog(@"[DeviceIdentifier] 获取设备标识符失败: key转换失败");
        return NULL;
    }
    
    // 构建查询字典
    NSDictionary* query = @{
        (__bridge NSString*)kSecClass: (__bridge NSString*)kSecClassGenericPassword,
        (__bridge NSString*)kSecAttrService: kStorageService,
        (__bridge NSString*)kSecAttrAccount: keyString,
        (__bridge NSString*)kSecReturnData: (__bridge NSNumber*)kCFBooleanTrue,
        (__bridge NSString*)kSecMatchLimit: (__bridge NSString*)kSecMatchLimitOne
    };
    
    // 执行查询
    CFTypeRef result = NULL;
    OSStatus status = SecItemCopyMatching((__bridge CFDictionaryRef)query, &result);
    
    if (status == errSecSuccess && result != NULL) {
        NSData* data = (__bridge_transfer NSData*)result;
        NSString* deviceId = [[NSString alloc] initWithData:data encoding:NSUTF8StringEncoding];
        
        if (deviceId && deviceId.length > 0) {
            // 返回C字符串，调用者需要负责释放内存
            char* cString = malloc(deviceId.length + 1);
            if (cString != NULL) {
                strcpy(cString, [deviceId UTF8String]);
                return cString;
            }
        }
    } else if (status != errSecItemNotFound) {
        NSLog(@"[DeviceIdentifier] 获取设备标识符失败，状态码: %d", (int)status);
    }
    
    return NULL;
}

/// 保存设备标识符到存储
/// 将设备标识符保存到iOS Keychain中
/// @param key 存储键值，格式：device_id_{包名}
/// @param deviceId 设备标识符字符串
void SaveDeviceIdToStorage(const char* key, const char* deviceId) {
    if (key == NULL || deviceId == NULL) {
        NSLog(@"[DeviceIdentifier] 保存设备标识符失败: key或deviceId为空");
        return;
    }
    
    NSString* keyString = [NSString stringWithUTF8String:key];
    NSString* deviceIdString = [NSString stringWithUTF8String:deviceId];
    
    if (keyString == nil || deviceIdString == nil) {
        NSLog(@"[DeviceIdentifier] 保存设备标识符失败: 字符串转换失败");
        return;
    }
    
    NSData* deviceIdData = [deviceIdString dataUsingEncoding:NSUTF8StringEncoding];
    if (deviceIdData == nil) {
        NSLog(@"[DeviceIdentifier] 保存设备标识符失败: 数据转换失败");
        return;
    }
    
    // 先删除已存在的项目
    NSDictionary* deleteQuery = @{
        (__bridge NSString*)kSecClass: (__bridge NSString*)kSecClassGenericPassword,
        (__bridge NSString*)kSecAttrService: kStorageService,
        (__bridge NSString*)kSecAttrAccount: keyString
    };
    SecItemDelete((__bridge CFDictionaryRef)deleteQuery);
    
    // 添加新项目
    NSDictionary* addQuery = @{
        (__bridge NSString*)kSecClass: (__bridge NSString*)kSecClassGenericPassword,
        (__bridge NSString*)kSecAttrService: kStorageService,
        (__bridge NSString*)kSecAttrAccount: keyString,
        (__bridge NSString*)kSecValueData: deviceIdData,
        (__bridge NSString*)kSecAttrAccessible: (__bridge NSString*)kSecAttrAccessibleWhenUnlocked
    };
    
    OSStatus status = SecItemAdd((__bridge CFDictionaryRef)addQuery, NULL);
    
    if (status == errSecSuccess) {
        NSLog(@"[DeviceIdentifier] 成功保存设备标识符到存储: %@", deviceIdString);
    } else {
        NSLog(@"[DeviceIdentifier] 保存设备标识符到存储失败，状态码: %d", (int)status);
    }
}

/// 从存储删除设备标识符
/// 从iOS Keychain中删除设备标识符
/// @param key 存储键值，格式：device_id_{包名}
/// @return 删除是否成功
bool DeleteDeviceIdFromStorage(const char* key) {
    if (key == NULL) {
        NSLog(@"[DeviceIdentifier] 删除设备标识符失败: key为空");
        return false;
    }
    
    NSString* keyString = [NSString stringWithUTF8String:key];
    if (keyString == nil) {
        NSLog(@"[DeviceIdentifier] 删除设备标识符失败: key转换失败");
        return false;
    }
    
    NSDictionary* deleteQuery = @{
        (__bridge NSString*)kSecClass: (__bridge NSString*)kSecClassGenericPassword,
        (__bridge NSString*)kSecAttrService: kStorageService,
        (__bridge NSString*)kSecAttrAccount: keyString
    };
    
    OSStatus status = SecItemDelete((__bridge CFDictionaryRef)deleteQuery);
    
    if (status == errSecSuccess) {
        NSLog(@"[DeviceIdentifier] 成功从存储删除设备标识符");
        return true;
    } else if (status == errSecItemNotFound) {
        NSLog(@"[DeviceIdentifier] 存储中未找到要删除的设备标识符");
        return true; // 未找到也算删除成功
    } else {
        NSLog(@"[DeviceIdentifier] 从存储删除设备标识符失败，状态码: %d", (int)status);
        return false;
    }
}

/// 释放C字符串内存
/// 释放由GetDeviceIdFromStorage返回的C字符串内存
/// @param str 需要释放的C字符串指针
void FreeCString(const char* str) {
    if (str != NULL) {
        free((void*)str);
    }
}
