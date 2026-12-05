using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using UnityEngine.SceneManagement;
public class ToastMgr : MonoBehaviour
{  
    [Header("内容")]
    public TextMeshProUGUI contentx;
    [Header("标题")]
    public TextMeshProUGUI titlex;
    [Header("ButtonCloseText")]
    public TextMeshProUGUI closetext;
    [Header("ButtonConfirm")]
    public TextMeshProUGUI confirmtext;
    [Header("动画")]
    public Animator _animator;
    
    private CanvasGroup cvgrptoast;

    private float alphaa;

    private bool toasting = false;
    private bool resumeManualModeAfterToast = false;
    private float _WillAlpha = 0f;
    private int nowtoasttopic = 0;

    /// <summary>大型提示框是否正开着（备份按钮等 HUD 元素据此隐藏）。</summary>
    public bool IsOpen => toasting;

    public static ToastMgr Instance { get; private set; }

    void Awake()
    {
        Instance = this;
    }

    void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

      void Start()
    {
        cvgrptoast = GetComponent<CanvasGroup>();
        nowtoasttopic = 0;
    }

    void Update()
    {
        alphaa = toasting ? 1f:0f;
        _WillAlpha = Mathf.Lerp(cvgrptoast.alpha,alphaa,Time.deltaTime*4f);
        cvgrptoast.alpha = _WillAlpha;
        cvgrptoast.interactable = toasting;
        cvgrptoast.blocksRaycasts = toasting;
        _animator.SetBool("Open",toasting);
    }
    void settoast(string _title, string _content, string _leftbutton, string _rightbutton)
    {
        if (!toasting)
        {
            resumeManualModeAfterToast = Transforming.Instance != null
                && Transforming.Instance.IsCamCanMove;
        }

        titlex.text = _title;
        contentx.text = _content;
        closetext.text = _leftbutton;
        confirmtext.text = _rightbutton;
        toasting = true;
        if (Transforming.Instance != null) Transforming.Instance.SetManualMode(false);
    }
    public void DeleteData()
    {
        nowtoasttopic = 1;
        settoast("删除配置文件和登录信息","现在你需要重启游戏，随后重新登录到备份服务器。点击“OK”以开始删除（需要重启应用程序）","我不要","删");
    }
    public void Gongdejiayi()
    {
        nowtoasttopic = 2;
        settoast("喵呜","喵德+1","好喵","好喵");
    }
    public void hideToast()
    {
        toasting = false;
        nowtoasttopic = 0;

        bool shouldResumeManualMode = resumeManualModeAfterToast;
        resumeManualModeAfterToast = false;
        if (shouldResumeManualMode && Transforming.Instance != null)
        {
            Transforming.Instance.SetManualMode(true);
        }
    }
public void confirmbut()
{
    StartCoroutine(confirmbutctn());
}
   public  IEnumerator confirmbutctn()
    {
        switch(nowtoasttopic){
            case 0:
            hideToast();
            break;
            case 1:
            ConfigManager.DeleteAllConfig();
            Debug.Log("删库");
            hideToast();
            Debug.Log("导航到loginui！");
            yield return new WaitForSeconds(1);
            SceneManager.LoadSceneAsync("Loading");
            Globaldata.WillGoSence = "LoginUI";
            break;
            case 2:
            Debug.Log("功德+1");
            hideToast();
            break;
        }
    }
}
