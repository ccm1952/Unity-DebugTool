using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;

#if SDKReview
#if UNITY_ANDROID
using Google.Play.Review;
#endif
#endif

#if UNITY_IOS
using UnityEngine.iOS;
#endif
using UnityEngine;
using Debug = UnityEngine.Debug;

public class ReviewManager : MonoBehaviour
{
    #region 单例

    private static ReviewManager _instance = null;

    public static ReviewManager Instance
    {
        get
        {
            if (_instance == null)
            {
                _instance = FindObjectOfType(typeof(ReviewManager)) as ReviewManager;
                if (_instance == null)
                {
                    GameObject go = new GameObject();
                    _instance = (ReviewManager)go.AddComponent(typeof(ReviewManager));
                    go.hideFlags = HideFlags.DontSave;
                    go.name = typeof(ReviewManager).Name;
                }
            }

            return _instance;
        }
    }

    public virtual void Awake()
    {
        DontDestroyOnLoad(this.gameObject);
        if (_instance == null)
        {
            _instance = this as ReviewManager;
        }
        else
        {
            GameObject.Destroy(this.gameObject);
        }
    }

    #endregion

#if SDKReview
#if UNITY_ANDROID
    private Google.Play.Review.ReviewManager _reviewManager;
    private static PlayReviewInfo _playReviewInfo;
#endif

    private void Start()
    {
#if UNITY_ANDROID
        _reviewManager = new Google.Play.Review.ReviewManager();
#endif
    }

    public void Review()
    {
#if UNITY_ANDROID
        Instance.OpenGooglePlayStore();
#elif UNITY_IOS
        Instance.OpenIOSReview();
#endif
    }

#if UNITY_ANDROID
    #region google 评分

    private void OpenGooglePlayStore()
    {
#if !UNITY_EDITOR
        StartCoroutine(AllInOneFlowCoroutine());
#endif
    }

    private IEnumerator RequestFlowCoroutine(bool isStepRequest)
    {
        Debug.Log("Initializing in-app review request flow");
        
        yield return new WaitUntil(()=>_reviewManager != null);
        yield return new WaitForEndOfFrame();
        var stopWatch = new Stopwatch();
        stopWatch.Start();
        var requestFlowOperation = _reviewManager.RequestReviewFlow();
        yield return requestFlowOperation;
        stopWatch.Stop();
        if (requestFlowOperation.Error != ReviewErrorCode.NoError)
        {
            yield break;
        }

        _playReviewInfo = requestFlowOperation.GetResult();

        if (isStepRequest)
        {
        }
    }

    private IEnumerator LaunchFlowCoroutine()
    {
        // Gives enough time to the UI to progress to full dimmed (not interactable) LaunchFlowButton
        // before the in-app review dialog is shown.
        yield return new WaitForSeconds(.1f);
        if (_playReviewInfo == null)
        {
            yield break;
        }

        var launchFlowOperation = _reviewManager.LaunchReviewFlow(_playReviewInfo);
        yield return launchFlowOperation;
        if (launchFlowOperation.Error != ReviewErrorCode.NoError)
        {
            yield break;
        }

        Debug.Log("In-app review launch is done!");
    }

    private IEnumerator AllInOneFlowCoroutine()
    {
        yield return new WaitForEndOfFrame();
        yield return new WaitForEndOfFrame();
        yield return StartCoroutine(RequestFlowCoroutine(false));
        yield return StartCoroutine(LaunchFlowCoroutine());
    }
    
    #endregion

#elif UNITY_IOS

    #region iOS 评分

    private void OpenIOSReview()
    {
#if !UNITY_EDITOR && UNITY_IOS
        Device.RequestStoreReview();
#endif
    }

    #endregion

#endif

#else
    public void Review()
    {
        Debug.LogError("没有设置 SDKReview 的宏， 评价界面无法正常打开，可以手动添加宏  SDKReview ");
    }
#endif
}