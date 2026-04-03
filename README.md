# ump工具
## 注意事项
GDPR 地区 GoogleUMP 封装。目前只支持Android平台

## 调用示例
~~~
    private void InitUMP()
    {
        Debug.Log("初始化 ump。 同时添加 测试设备 ID= " + SystemInfo.deviceUniqueIdentifier);
        UMPModule.Instance.InitializeAuto((tag)=>
        {
            MaxSdk.SetHasUserConsent(tag);
        }
#if DEBUG
            , SystemInfo.deviceUniqueIdentifier
#endif
            );
    }
    
    
    // 测试按钮
    DebugSet.RegistDebugMenu(new DebugSet.DebugMenu[]
    {
        new DebugSet.DebugMenu()
        {
            Text = "设置UMP Reset",
            Type = DebugSet.DebugMenuType.Button,
            OnClick = (ref DebugSet.DebugMenu menu) =>
            {
                UMPModule.Instance.Reset();
            }
        },
        new DebugSet.DebugMenu()
        {
            Text = "展示 ump ",
            Type = DebugSet.DebugMenuType.Button,
            OnClick = (ref DebugSet.DebugMenu menu) =>
            {
                Debug.Log($"检查是否需要隐私选项入口 = {UMPModule.Instance.IsPrivacyOptionsRequired()}");
                UMPModule.Instance.ShowPrivacyOptionsForm();
            }
        }
    });

~~~