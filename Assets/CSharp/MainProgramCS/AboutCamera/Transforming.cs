using UnityEngine;
using UnityEngine.AI;
using UnityEngine.InputSystem;

/// <summary>
/// 摄像机控制器：
/// 1. 未绑定时是自由相机（按 M 进入/退出）；
/// 2. 绑定到 JumpMeow 后进入第一人称直接操控：
///    - 鼠标/触摸控制身体朝向 + 头部俯仰；
///    - WASD/左半屏摇杆控制走跑蹲；
///    - 移动输入转发给 movemeow，由它真正移动角色。
/// </summary>
[DefaultExecutionOrder(10000)]
public class Transforming : MonoBehaviour
{
    private Vector3 Velocity = Vector3.zero;

    [Header("相机路径点（唯一）")]
    public Transform MainUIPos;

    [Header("相机状态")]
    public bool IsCamCanMove = false;

    [Tooltip("关闭后不响应鼠标/触摸转向，也不能按J开关跟随")]
    public bool inputEnabled = true;

    [Header("移动与旋转参数")]
    public float rotateSpeed = 0.2f;
    public float walkSpeed = 5f;      // 自由相机走路速度
    public float runSpeed = 9f;       // 自由相机跑步速度
    public float crouchSpeed = 2.5f;  // 自由相机蹲下移动速度

    [Header("跑步")]
    public float mobileRunThreshold = 0.7f;

    [Header("蹲下（仅自由相机生效）")]
    public float standHeight = 0f;
    public float crouchHeight = -0.6f;
    public float crouchLerpSpeed = 10f;

    [Header("头部起伏（仅自由相机生效）")]
    public float bobFrequency = 8f;
    public float bobAmplitudeWalk = 0.03f;
    public float bobAmplitudeRun = 0.06f;
    public float bobReturnSpeed = 8f;

    [Header("绑定跟随设置")]
    public Transform followTarget;
    public Transform headBone;
    public Transform viewYawBase;
    public Vector3 followLocalOffset = new Vector3(0f, 0f, 0.1f);

    [Header("第三人称（附身时视角缩放）")]
    [Tooltip("附身时的相机偏移：Y 抬高、Z 向后拉远，形成第三人称。第一人称时该偏移为 0")]
    public Vector3 thirdPersonOffset = new Vector3(0f, 0.6f, -1.8f);
    [Tooltip("第三人称缩放（双指捏合 / 鼠标滚轮）。1 = 最大距离，0 = 完全第一人称")]
    public float zoomSensitivity = 0.15f;
    public float minZoomDistance = 0.5f;  // 最小距离限制，防止缩出地图
    public float maxZoomDistance = 8f;    // 最大缩放距离
    [Tooltip("缩放平滑速度，越大越跟手")]
    public float zoomSmoothSpeed = 10f;
    public bool allowThirdPerson = true;  // 是否启用第三人称缩放

    [Header("绑定行为")]
    [Tooltip("绑定成功后自动进入第一人称操控模式。手机上没有 M 键，开启后点“Be JumpMeow”就能直接走。")]
    public bool enterManualModeOnBind = true;

    [Tooltip("如果这次操控模式是“绑定”自动进入的，取消绑定时自动退出，避免手机端没有 M 键退不出来。")]
    public bool exitManualModeWhenAutoBoundReleased = true;

    [Header("视角限制")]
    public bool limitFirstPersonLook = true;
    public Vector2 firstPersonPitchRange = new Vector2(-70f, 70f);

    [Header("其他设置")]
    public bool useRigidbodyWhenAvailable = true;
    public Key bindHotkey = Key.J;
    public bool disableNavObstacleWhenBound = true;

    [Header("相机碰撞（自由相机不穿墙）")]
    [Tooltip("自由相机移动时用 CharacterController 挡墙。关闭则直接穿墙（旧行为）")]
    public bool useCameraCollision = true;
    [Tooltip("相机对象上没有 CharacterController 时自动添加一个（场景里已有的会直接复用）")]
    public bool autoAddCameraCollider = true;
    [Tooltip("自动添加时的碰撞体半径/高度（复用已有 CharacterController 时不动它的参数）")]
    public float cameraColliderRadius = 0.35f;
    public float cameraColliderHeight = 1.2f;

    // ---- 运行时变量 ----
    private Vector3 targetMovePoint = Vector3.zero;
    private Quaternion targetRotation = Quaternion.identity;

    private float pitch = 0f;
    private float yaw = 0f;
    public static Transforming Instance;

    private bool isFirstMouseDelta = true;

    // 触摸摇杆
    // 注意：用 Touchscreen.current.touches 的**槽位下标**标识手指，不要用 touchId。
    // touchId 在抬手/复用时可能读不到稳定值，一旦对不上就会让角色永久卡住（手感全废）。
    private int moveTouchSlot = -1;
    private int lookTouchSlot = -1;
    private Vector2 joystickOrigin;
    private Vector2 joystickInput;

    // 状态
    private bool isRunning = false;
    private bool isCrouching = false;

    // 相机碰撞 / 穿墙模式
    private CharacterController _cameraCc;
    private bool _noClip;
    private float _ccVerticalVelocity;
    private Vector3 _ccBaseCenter;

    // 第三人称缩放
    private float _zoom = 1f;              // 0=第一人称，1=最远第三人称
    private float _zoomSmoothed = 1f;      // 平滑后的缩放值

    // 视觉偏移（仅自由相机）
    private float bobOffsetY = 0f;
    private float bobPhase = 0f;
    private float currentCrouchY = 0f;
    private float appliedVisualOffsetY = 0f;

    // ---- 绑定跟随内部变量 ----
    private bool _isBound;
    private bool _manualModeEnteredByBinding;
    private Transform _writeTarget;    // 头部骨骼（只转俯仰）
    private Transform _yawBase;        // 身体根（转左右朝向）
    private Rigidbody _followRb;       // 目标刚体
    private movemeow _targetMoveMeow;  // 目标移动组件

    private NavMeshObstacle[] _cameraObstacles;
    private bool[] _obstaclePrevEnabled;

    // 初始 UI 相机位，取消绑定自动退出操控时回到这里，避免相机卡在角色头骨里
    private Vector3 _defaultMainUIPos;
    private Quaternion _defaultMainUIRotation;
    private bool _hasDefaultMainUI;

    public bool IsCameraBound => _isBound;

    private void Awake()
    {
        Instance = this;
        EnsureCameraCollider();
    }

    private void OnDestroy()
    {
        if (Instance == this) Instance = null;
    }

    private bool IsSettingsOpen()
    {
        return SettingsShower.Instance != null && SettingsShower.Instance.isOpenSettings;
    }

    #region 对外接口
    /// <summary>M 键/自由相机按钮：进入或退出第一人称模式。</summary>
    public void ToggleMoveCam()
    {
        if (IsSettingsOpen())
        {
            Debug.Log("[相机] 设置面板打开中，禁止切换手动模式。");
            return;
        }

        if (IsCamCanMove)
        {
            // 退出时顺便解绑，避免“人还绑着但已经不能动”的半吊子状态
            if (_isBound) SetBindFollow(false);

            // 绑定如果是自动进入操控的，上面解绑时已经回到默认 UI 相机了；
            // 这里再 Exit 一次会把相机重新钉在角色头部，所以要判断一下。
            if (IsCamCanMove) SetManualMode(false);
        }
        else
        {
            SetManualMode(true);
        }

        _manualModeEnteredByBinding = false;
    }

    /// <summary>直接绑到 JumpMeow（手机按钮最稳妥的入口）。</summary>
    public void EnterPlayerControl()
    {
        SetBindFollow(true);
    }

    /// <summary>松开 JumpMeow，回到自由相机/UI 相机。</summary>
    public void ExitPlayerControl()
    {
        SetBindFollow(false);
    }

    public void SitDown() => ToggleCrouch();

    private void ToggleCrouch()
    {
        if (IsSettingsOpen()) return;

        // 附身时没有蹲下功能：强制站立
        if (_isBound)
        {
            isCrouching = false;
            return;
        }

        isCrouching = !isCrouching;
    }

    // ---- 穿墙模式（给 UGUI 按钮绑定用） ----

    /// <summary>穿墙模式开关。绑到 UGUI Button 的 OnClick 即可：开着=相机无视碰撞体直接穿墙。</summary>
    public void ToggleNoClip() => SetNoClip(!_noClip);

    /// <summary>设置穿墙模式。true=穿墙（碰撞失效），false=正常挡墙。</summary>
    public void SetNoClip(bool on)
    {
        _noClip = on;
        RefreshCameraCollider();
        ToastEnterAnimation.instance.toastit($"[相机] 穿墙模式：{(_noClip ? "开（直接穿过墙壁）" : "关（碰撞挡墙）")}");
    }

    /// <summary>当前是否处于穿墙模式。</summary>
    public bool IsNoClip => _noClip;

    public void SetInputEnabled(bool on)
    {
        inputEnabled = on;
        if (!on)
        {
            moveTouchSlot = -1;
            lookTouchSlot = -1;
            joystickInput = Vector2.zero;
            isFirstMouseDelta = true;
        }
    }

    /// <summary>
    /// 内部/外部共用的“进入第一人称”入口。
    /// 注意：不会自动绑定角色。
    /// </summary>
    public void SetManualMode(bool on)
    {
        if (on && IsSettingsOpen()) return;

        IsCamCanMove = on;

        if (on)
        {
            Vector3 from = transform.eulerAngles;
            if (_isBound && _writeTarget != null) from = _writeTarget.eulerAngles;

            pitch = NormalizeAngle(from.x);
            yaw = _isBound
                ? NormalizeAngle(_yawBase != null ? _yawBase.eulerAngles.y : from.y)
                : NormalizeAngle(from.y);

            float lo = Mathf.Min(firstPersonPitchRange.x, firstPersonPitchRange.y);
            float hi = Mathf.Max(firstPersonPitchRange.x, firstPersonPitchRange.y);
            pitch = Mathf.Clamp(pitch, lo, hi);

            if (Mouse.current != null)
            {
                Cursor.visible = false;
                Cursor.lockState = CursorLockMode.Locked;
                isFirstMouseDelta = true;
            }
        }
        else
        {
            ForceExitManualMode();
        }

        moveTouchSlot = -1;
        lookTouchSlot = -1;
        joystickInput = Vector2.zero;

        RefreshCameraCollider();
    }

    /// <summary>
    /// 取消绑定、回到自由相机时，把 MainUIPos 放到“当前相机的位置”，
    /// 这样退附身时镜头停在猫猫当前位置，不会跳回初始 UI 相机位。
    /// </summary>
    private void ExitManualToDefaultCamera()
    {
        IsCamCanMove = false;
        isRunning = false;
        isCrouching = false;
        bobOffsetY = 0f;
        currentCrouchY = 0f;
        appliedVisualOffsetY = 0f;
        Velocity = Vector3.zero;

        if (MainUIPos != null)
        {
            // MainUIPos 先到当前相机位，再让相机平滑回去
            MainUIPos.position = transform.position;
            MainUIPos.rotation = transform.rotation;
            targetMovePoint = transform.position;
            targetRotation = transform.rotation;
        }
        else
        {
            targetMovePoint = transform.position;
            targetRotation = transform.rotation;
        }

        if (Mouse.current != null)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        RefreshCameraCollider();
    }
    #endregion

    #region 绑定跟随核心
    public void ToggleBindFollow() => SetBindFollow(!_isBound);

    public void SetBindFollow(bool on)
    {
        if (on)
        {
            if (IsSettingsOpen())
            {
                Debug.Log("[相机] 设置面板打开中，禁止绑定角色。");
                return;
            }

            if (_isBound) return;

            if (followTarget == null) ResolveFollowTarget();

            if (followTarget == null)
            {
                Debug.LogWarning("[相机] 未设置followTarget，也没有在场景里找到 movemeow，无法绑定。");
                return;
            }

            _isBound = true;

            // 附身强制起身：附身时没有蹲下功能
            isCrouching = false;

            // 关键修复：followTarget 在场景里被设成了头部骨骼，
            // movemeow 实际挂在它的父级/根节点上，所以必须向上找，不能只 GetComponent。
            _targetMoveMeow = ResolveMoveMeow(followTarget);

            _yawBase = ResolveYawBase();
            _writeTarget = ResolveHeadBone();

            if (_yawBase == null)
                _yawBase = _targetMoveMeow != null ? _targetMoveMeow.transform : followTarget.root;

            if (_writeTarget == null)
                _writeTarget = followTarget;

            _followRb = useRigidbodyWhenAvailable && _yawBase != null
                ? _yawBase.GetComponent<Rigidbody>()
                : null;

            // 初始化视角：对齐当前身体朝向和头部俯仰，绑定不跳帧
            if (_yawBase != null)
                yaw = NormalizeAngle(_yawBase.eulerAngles.y);
            if (_writeTarget != null)
                pitch = NormalizeAngle(_writeTarget.localEulerAngles.x);

            Velocity = Vector3.zero;
            SetCameraNavObstacles(false);

            // 绑定即进入操控模式：手机端没有 M 键，不自动进入的话只能转镜头不能走。
            if (enterManualModeOnBind && !IsCamCanMove)
            {
                SetManualMode(true);
                _manualModeEnteredByBinding = true;
            }
            else
            {
                _manualModeEnteredByBinding = false;
            }

            if (_targetMoveMeow == null)
            {
                Debug.LogError(
                    $"[相机] 已绑定 {followTarget.name}，但没有找到 movemeow 组件（已向父级/子级/场景查找）。" +
                    "角色将无法移动，请检查 JumpMeow 根节点上是否挂了 movemeow。", this);
            }
            else
            {
                _targetMoveMeow.EnterDirectControl();
            }

            RefreshCameraCollider();
            Debug.Log($"[相机] 已绑定到 {followTarget.name}，移动组件: {(_targetMoveMeow != null ? _targetMoveMeow.name : "无")}");
        }
        else
        {
            if (!_isBound) return;

            // 退出直接控制模式（必须在解绑前调用）
            _targetMoveMeow?.ExitDirectControl();

            _isBound = false;
            _writeTarget = null;
            _yawBase = null;
            _followRb = null;
            _targetMoveMeow = null;

            SetCameraNavObstacles(true);

            // 解绑后相机从当前位置过渡，不瞬移
            targetMovePoint = transform.position;
            targetRotation = transform.rotation;
            Velocity = Vector3.zero;

            // 只要还处在操控模式，解绑时一律回默认 UI 相机位。
            // 否则相机留在角色头顶（"飞到空中"），之后退出操控时还会把 MainUIPos 钉在头上。
            bool shouldExitManual = IsCamCanMove;
            _manualModeEnteredByBinding = false;

            if (shouldExitManual && exitManualModeWhenAutoBoundReleased)
                ExitManualToDefaultCamera();

            RefreshCameraCollider();
            Debug.Log("[相机] 已取消绑定。");
        }
    }

    public void BindTo(Transform newTarget)
    {
        if (newTarget == null) return;

        if (_isBound) SetBindFollow(false);

        followTarget = newTarget;
        SetBindFollow(true);
    }

    /// <summary>followTarget 没在 Inspector 里拖时，自动找场景里的 JumpMeow。</summary>
    private void ResolveFollowTarget()
    {
        if (followTarget != null) return;

        movemeow move = ResolveMoveMeow(null);
        if (move != null)
        {
            followTarget = move.transform;
            Debug.Log($"[相机] followTarget 为空，已自动使用场景中的 {move.name}");
        }
    }

    /// <summary>
    /// 找真正负责移动的 movemeow。
    /// followTarget 可能是头部骨骼，所以必须依次向自己、父级、子级、场景兜底查找。
    /// </summary>
    private movemeow ResolveMoveMeow(Transform target)
    {
        if (target != null)
        {
            movemeow move = target.GetComponent<movemeow>();
            if (move == null) move = target.GetComponentInParent<movemeow>(true);
            if (move == null) move = target.GetComponentInChildren<movemeow>(true);
            if (move != null) return move;
        }

        if (movemeow.Instance != null) return movemeow.Instance;
        return Object.FindFirstObjectByType<movemeow>();
    }

    private Transform ResolveHeadBone()
    {
        if (headBone != null) return headBone;
        if (followTarget == null) return null;

        AI_LookAt ai = followTarget.GetComponent<AI_LookAt>();
        if (ai == null) ai = followTarget.GetComponentInParent<AI_LookAt>();
        if (ai == null) ai = followTarget.GetComponentInChildren<AI_LookAt>();
        if (ai != null && ai.headBone != null) return ai.headBone;

        Transform namedHead = FindHeadBoneByName(followTarget);
        if (namedHead != null) return namedHead;

        return followTarget;
    }

    /// <summary>兜底：在模型层级里找名字像 Head 的骨骼。</summary>
    private static Transform FindHeadBoneByName(Transform root)
    {
        if (root == null) return null;

        Transform[] all = root.GetComponentsInChildren<Transform>(true);
        for (int i = 0; i < all.Length; i++)
        {
            Transform t = all[i];
            if (t == root) continue;

            string lower = t.name.ToLowerInvariant();
            if (lower == "head" || lower.EndsWith("_head") || lower.EndsWith("head"))
            {
                if (!lower.Contains("hair") && !lower.Contains("headwear"))
                    return t;
            }
        }

        return null;
    }

    private Transform ResolveYawBase()
    {
        // 移动方向是按 movemeow 所在物体的 transform.forward 算的，
        // 所以左右转向必须写回同一个物体；否则视角转了，W 还是朝旧方向走。
        // 模型换骨骼/重挂组件后 viewYawBase 很容易拖错，这里以移动组件为准。
        if (_targetMoveMeow != null)
            return _targetMoveMeow.transform;

        if (viewYawBase != null) return viewYawBase;

        if (followTarget == null) return null;

        for (Transform t = followTarget; t != null; t = t.parent)
        {
            if (t.GetComponent<movemeow>() != null) return t;
            if (t.GetComponent<Animator>() != null) return t;
            if (t.GetComponent<Rigidbody>() != null) return t;
        }
        return followTarget.root;
    }

    public bool IsCameraBoundTo(Transform t)
    {
        if (!_isBound || followTarget == null || t == null) return false;
        return t == followTarget || t.IsChildOf(followTarget) || followTarget.IsChildOf(t);
    }

    private void SetCameraNavObstacles(bool restore)
    {
        if (restore || !disableNavObstacleWhenBound)
        {
            if (_cameraObstacles == null) return;
            for (int i = 0; i < _cameraObstacles.Length; i++)
            {
                if (_cameraObstacles[i] != null)
                    _cameraObstacles[i].enabled = _obstaclePrevEnabled[i];
            }
            _cameraObstacles = null;
            _obstaclePrevEnabled = null;
            return;
        }

        _cameraObstacles = GetComponents<NavMeshObstacle>();
        _obstaclePrevEnabled = new bool[_cameraObstacles.Length];
        for (int i = 0; i < _cameraObstacles.Length; i++)
        {
            _obstaclePrevEnabled[i] = _cameraObstacles[i].enabled;
            _cameraObstacles[i].enabled = false;
        }
    }
    #endregion

    #region 内部方法
    private void ForceExitManualMode()
    {
        if (MainUIPos != null && !_isBound)
        {
            // appliedVisualOffsetY 是当前真正叠加在相机上的视觉偏移（蹲下/起伏），
            // 用它反推逻辑位置；用 bob+crouch 会在两者不同步时把相机/主锚点带飞。
            Vector3 logicalPos = transform.position - new Vector3(0f, appliedVisualOffsetY, 0f);
            MainUIPos.position = logicalPos;
            MainUIPos.rotation = transform.rotation;
            targetMovePoint = logicalPos;
            targetRotation = transform.rotation;
            Velocity = Vector3.zero;
        }

        if (!_isBound && MainUIPos == null)
        {
            targetMovePoint = transform.position;
            targetRotation = transform.rotation;
            Velocity = Vector3.zero;
        }

        IsCamCanMove = false;
        isRunning = false;
        isCrouching = false;
        bobOffsetY = 0f;
        currentCrouchY = 0f;
        // 必须清零：不清的话下次进入操控时 ApplyVisualOffset 会按旧偏移把相机顶高一截（"飞到空中"）
        appliedVisualOffsetY = 0f;

        if (Mouse.current != null)
        {
            Cursor.visible = true;
            Cursor.lockState = CursorLockMode.None;
        }

        RefreshCameraCollider();
    }

    private float NormalizeAngle(float angle)
    {
        angle %= 360f;
        if (angle > 180f) angle -= 360f;
        if (angle < -180f) angle += 360f;
        return angle;
    }

    void Start()
    {
        pitch = NormalizeAngle(transform.eulerAngles.x);
        yaw = NormalizeAngle(transform.eulerAngles.y);
        IsCamCanMove = false;
        isRunning = false;
        isCrouching = false;
        bobOffsetY = 0f;
        currentCrouchY = 0f;

        Cursor.visible = true;
        Cursor.lockState = CursorLockMode.None;

        if (MainUIPos != null)
        {
            _defaultMainUIPos = MainUIPos.position;
            _defaultMainUIRotation = MainUIPos.rotation;
            _hasDefaultMainUI = true;

            targetMovePoint = MainUIPos.position;
            targetRotation = MainUIPos.rotation;
        }

        RefreshCameraCollider();
    }

    private void MoveCamera()
    {
        if (_isBound) return;

        if (!IsCamCanMove)
        {
            transform.position = Vector3.SmoothDamp(transform.position, targetMovePoint, ref Velocity, 0.3f);
            float k = 1f - Mathf.Exp(-3f * Time.deltaTime);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRotation, k);

            bobOffsetY = Mathf.Lerp(bobOffsetY, 0f, 1f - Mathf.Exp(-bobReturnSpeed * Time.deltaTime));
            currentCrouchY = Mathf.Lerp(currentCrouchY, 0f, 1f - Mathf.Exp(-crouchLerpSpeed * Time.deltaTime));
        }
    }
    #endregion

    #region 相机碰撞 / 穿墙模式
    /// <summary>拿/补相机上的 CharacterController（场景里已有就复用，不动它的参数）。</summary>
    private void EnsureCameraCollider()
    {
        _cameraCc = GetComponent<CharacterController>();
        if (_cameraCc != null)
        {
            _ccBaseCenter = _cameraCc.center;
            return;
        }

        if (!useCameraCollision || !autoAddCameraCollider) return;

        _cameraCc = gameObject.AddComponent<CharacterController>();
        _cameraCc.center = Vector3.zero;
        _cameraCc.height = cameraColliderHeight;
        _cameraCc.radius = cameraColliderRadius;
        _cameraCc.stepOffset = 0f;
        _cameraCc.slopeLimit = 180f;
        _cameraCc.minMoveDistance = 0.001f;
        _cameraCc.enableOverlapRecovery = true;
        _cameraCc.enabled = false; // 由 RefreshCameraCollider 统一开关
        _ccBaseCenter = _cameraCc.center;
        Debug.Log("[相机] 自动添加了 CharacterController，自由相机移动将不再穿墙。");
    }

    /// <summary>
    /// 只在“自由相机手动移动、且没蹲下”时启用相机碰撞；
    /// 绑定跟随 / 回 UI 位 / 蹲下期间关掉，避免和视觉偏移、直接写 Transform 打架。
    /// </summary>
    private void RefreshCameraCollider()
    {
        if (_cameraCc == null) return;
        bool want = useCameraCollision && !_noClip && IsCamCanMove && !_isBound && !isCrouching;
        if (_cameraCc.enabled != want)
        {
            _cameraCc.enabled = want;
            _ccVerticalVelocity = 0f;
        }
    }

    /// <summary>统一的相机位移入口：有启用中的 CharacterController 就走它（挡墙），否则直接写 Transform。</summary>
    private void MoveFreeCamera(Vector3 worldDelta)
    {
        if (worldDelta == Vector3.zero) return;

        if (_cameraCc != null && _cameraCc.enabled)
        {
            // CharacterController 不会自己带重力：从高处走下坡/台阶时，没有地面支撑就往下掉。
            // 用持续累加的重力速度补竖直分量，落地（CollisionFlags.Below）时清零。
            _ccVerticalVelocity += Physics.gravity.y * Time.deltaTime;
            if (_ccVerticalVelocity < -40f) _ccVerticalVelocity = -40f;

            Vector3 motion = worldDelta + Vector3.up * (_ccVerticalVelocity * Time.deltaTime);
            CollisionFlags flags = _cameraCc.Move(motion);
            if ((flags & CollisionFlags.Below) != 0 && _ccVerticalVelocity < 0f)
                _ccVerticalVelocity = 0f;
        }
        else
        {
            transform.position += worldDelta;
        }
    }
    #endregion

    void Update()
    {
        if (IsSettingsOpen())
        {
            if (IsCamCanMove) ForceExitManualMode();
            MoveCamera();
            return;
        }

        if (Keyboard.current != null && Keyboard.current.mKey.wasPressedThisFrame)
            ToggleMoveCam();

        bool canUseInput = IsCamCanMove && inputEnabled;

        if (canUseInput && Keyboard.current != null && bindHotkey != Key.None
            && Keyboard.current[bindHotkey].wasPressedThisFrame)
        {
            ToggleBindFollow();
        }

        if (canUseInput)
        {
            HandleFirstPerson();
        }
        else
        {
            if (!_isBound && MainUIPos != null)
            {
                targetMovePoint = MainUIPos.position;
                targetRotation = MainUIPos.rotation;
            }
            MoveCamera();
        }
    }

    #region 第一人称输入处理
    private void HandleFirstPerson()
    {
        if (!IsCamCanMove || !inputEnabled) return;

        Vector2 moveInput = Vector2.zero;
        Vector2 lookInput = Vector2.zero;
        bool runKey = false;
        bool crouchToggleKey = false;
        float zoomInput = 0f;   // 滚轮 / 双指捏合缩放量（正=拉远，负=拉近）

        // 1. 电脑端输入
        if (Keyboard.current != null && Mouse.current != null)
        {
            if (Keyboard.current.wKey.isPressed) moveInput.y += 1;
            if (Keyboard.current.sKey.isPressed) moveInput.y -= 1;
            if (Keyboard.current.dKey.isPressed) moveInput.x += 1;
            if (Keyboard.current.aKey.isPressed) moveInput.x -= 1;

            runKey = Keyboard.current.leftShiftKey.isPressed || Keyboard.current.rightShiftKey.isPressed;
            crouchToggleKey = Keyboard.current.ctrlKey.wasPressedThisFrame
                           || Keyboard.current.cKey.wasPressedThisFrame;

            if (isFirstMouseDelta) isFirstMouseDelta = false;
            else lookInput = Mouse.current.delta.ReadValue() * 0.1f;

            // 滚轮缩放
            Vector2 scroll = Mouse.current.scroll.ReadValue();
            zoomInput += -scroll.y * zoomSensitivity;
        }

        // 2. 手机端触摸输入
        if (Touchscreen.current != null)
        {
            var touches = Touchscreen.current.touches;
            int touchCount = touches.Count;

            // 每帧先校验角色槽位是否还活着。
            // 抬手时靠 touchId 匹配容易漏（touchId 会复用/读不到稳定值），一旦漏掉角色就永久卡住，
            // 表现为"移动和视角全都不听使唤"。这里以 press.isPressed 为准，绝不残留。
            if (moveTouchSlot >= 0 && (moveTouchSlot >= touchCount || !touches[moveTouchSlot].press.isPressed))
            {
                moveTouchSlot = -1;
                joystickInput = Vector2.zero;
            }
            if (lookTouchSlot >= 0 && (lookTouchSlot >= touchCount || !touches[lookTouchSlot].press.isPressed))
            {
                lookTouchSlot = -1;
            }

            // ---- 双指捏合缩放 ----
            // 只认「右半屏（视角区）里两根正在按下的手指」，且排除摇杆槽位。
            // 左手摇杆 + 右手转视角时，摇杆手指在左半屏、会被直接排除，绝不会被当成缩放。
            bool pinchActive = false;
            if (allowThirdPerson && touchCount > 0)
            {
                int s0 = -1, s1 = -1;
                for (int i = 0; i < touchCount; i++)
                {
                    if (i == moveTouchSlot) continue;
                    if (!touches[i].press.isPressed) continue;
                    if (touches[i].position.ReadValue().x < Screen.width * 0.5f) continue;
                    if (s0 < 0) s0 = i;
                    else if (s1 < 0) s1 = i;
                }

                if (s0 >= 0 && s1 >= 0)
                {
                    Vector2 p0 = touches[s0].position.ReadValue();
                    Vector2 p1 = touches[s1].position.ReadValue();
                    Vector2 d0 = touches[s0].delta.ReadValue();
                    Vector2 d1 = touches[s1].delta.ReadValue();
                    float prevDist = ((p1 - d1) - (p0 - d0)).magnitude;
                    float curDist = (p1 - p0).magnitude;
                    float change = curDist - prevDist;

                    // 反向位移判定：真捏合时两指沿连线方向一正一负（相向/背向）；
                    // 转视角时两指多为同向平移，点积为正，不会命中。
                    Vector2 axis = (p1 - p0).sqrMagnitude > 0.0001f ? (p1 - p0).normalized : Vector2.right;
                    bool opposed = Vector2.Dot(d0, axis) * Vector2.Dot(d1, axis) < 0f;

                    if (prevDist > 0.01f && Mathf.Abs(change) > 0.5f && opposed)
                    {
                        pinchActive = true;
                        // 取负号：两指分开(change>0) = 放大 = 相机拉近(_zoom 减小)。
                        // _zoom 的语义是 0=第一人称(最近)、1=最远第三人称。
                        // 与滚轮的 -scroll.y 方向保持一致。
                        zoomInput -= change * (zoomSensitivity * 0.02f);
                    }
                }
            }

            // 分配新的手指角色（槽位下标，稳定可靠）
            for (int i = 0; i < touchCount; i++)
            {
                if (!touches[i].press.wasPressedThisFrame) continue;
                Vector2 touchPos = touches[i].position.ReadValue();
                if (touchPos.x < Screen.width * 0.5f)
                {
                    // 槽位可能被抬起后再复用给新手指：此时要重置摇杆原点，否则一开始就被拉偏
                    if (moveTouchSlot < 0 || moveTouchSlot == i)
                    {
                        moveTouchSlot = i;
                        joystickOrigin = touchPos;
                        joystickInput = Vector2.zero;
                    }
                }
                else
                {
                    if (lookTouchSlot < 0 || lookTouchSlot == i)
                        lookTouchSlot = i;
                }
            }

            // 应用移动（摇杆）
            if (moveTouchSlot >= 0)
            {
                Vector2 touchPos = touches[moveTouchSlot].position.ReadValue();
                Vector2 delta = touchPos - joystickOrigin;
                float maxDist = 100f;
                if (delta.magnitude > maxDist) delta = delta.normalized * maxDist;
                joystickInput = delta / maxDist;
                moveInput = joystickInput;
                if (joystickInput.magnitude > mobileRunThreshold) runKey = true;
            }

            // 应用视角旋转（捏合期间不转视角，两者互斥）
            if (!pinchActive && lookTouchSlot >= 0)
            {
                lookInput = touches[lookTouchSlot].delta.ReadValue() * 0.05f;
            }
        }

        // 3. 状态判定（附身时没有蹲下功能，强制站立）
        bool prevCrouching = isCrouching;
        if (crouchToggleKey && !_isBound) isCrouching = !isCrouching;
        if (_isBound) isCrouching = false;
        isRunning = runKey && moveInput.sqrMagnitude > 0.01f;
        if (isCrouching) isRunning = false;

        // 蹲下/站起状态切换时，刷新相机碰撞体（蹲下时关 CC，纯视觉下移；站起时恢复）
        if (isCrouching != prevCrouching)
            RefreshCameraCollider();

        // 3.5 第三人称缩放（附身时有效）
        if (allowThirdPerson && zoomInput != 0f)
        {
            _zoom = Mathf.Clamp01(_zoom + zoomInput);
        }
        _zoomSmoothed = Mathf.Lerp(_zoomSmoothed, _zoom, 1f - Mathf.Exp(-zoomSmoothSpeed * Time.deltaTime));

        // 4. 应用视角旋转
        if (lookInput != Vector2.zero)
        {
            pitch -= lookInput.y * rotateSpeed;
            yaw += lookInput.x * rotateSpeed;

            // 俯仰角限制（绑定/自由模式通用）
            float lo = Mathf.Min(firstPersonPitchRange.x, firstPersonPitchRange.y);
            float hi = Mathf.Max(firstPersonPitchRange.x, firstPersonPitchRange.y);
            pitch = Mathf.Clamp(pitch, lo, hi);
        }

        if (!_isBound)
        {
            // 自由相机：直接旋转相机
            transform.rotation = Quaternion.Euler(pitch, yaw, 0);
        }
        else
        {
            // 绑定模式：旋转身体根Yaw + 头部Pitch
            ApplyBodyRotation();
        }

        // 5. 应用移动
        if (!_isBound)
        {
            // 自由相机：移动相机自身
            UpdateFreeCameraMovement(moveInput);
        }
        else
        {
            // 绑定模式：转发输入给角色移动组件
            if (_targetMoveMeow != null)
                _targetMoveMeow.SetMoveInput(moveInput, isRunning, isCrouching);
        }

        // 6. 自由相机专属：蹲下与头部起伏
        if (!_isBound)
        {
            UpdateFreeCameraBob(moveInput);
            UpdateFreeCameraCrouch();
            ApplyVisualOffset();
        }
    }

    // 绑定模式：写入身体旋转 + 头部俯仰
    private void ApplyBodyRotation()
    {
        if (_yawBase == null) return;

        // 身体Y轴旋转
        Quaternion bodyRot = Quaternion.Euler(0f, yaw, 0f);
        if (_followRb != null && _yawBase == _followRb.transform)
        {
            _followRb.MoveRotation(bodyRot);
        }
        else
        {
            _yawBase.rotation = bodyRot;
        }

        // 头部X轴俯仰（本地旋转）。如果没找到头骨，_writeTarget 可能等于身体根，
        // 这时不能再写 localRotation，否则会把身体Yaw覆盖掉。
        if (_writeTarget != null && _writeTarget != _yawBase)
        {
            _writeTarget.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }
    }

    // 自由相机移动（有 CharacterController 时走碰撞，不穿墙）
    private void UpdateFreeCameraMovement(Vector2 moveInput)
    {
        float speed = isCrouching ? crouchSpeed : (isRunning ? runSpeed : walkSpeed);
        if (moveInput == Vector2.zero) return;

        Vector3 forward = transform.forward;
        Vector3 right = transform.right;
        forward.y = 0; forward.Normalize();
        right.y = 0; right.Normalize();

        Vector3 moveDir = (forward * moveInput.y + right * moveInput.x).normalized;
        MoveFreeCamera(moveDir * speed * Time.deltaTime);
    }

    // 自由相机头部起伏
    private void UpdateFreeCameraBob(Vector2 moveInput)
    {
        if (moveInput != Vector2.zero)
        {
            float bobAmp = isRunning ? bobAmplitudeRun : bobAmplitudeWalk;
            bobPhase += bobFrequency * Time.deltaTime * (isRunning ? 1.4f : 1f);
            float targetBob = Mathf.Sin(bobPhase) * bobAmp;
            bobOffsetY = Mathf.Lerp(bobOffsetY, targetBob, 1f - Mathf.Exp(-12f * Time.deltaTime));
        }
        else
        {
            bobOffsetY = Mathf.Lerp(bobOffsetY, 0f, 1f - Mathf.Exp(-bobReturnSpeed * Time.deltaTime));
            bobPhase = 0f;
        }
    }

    // 自由相机蹲下高度
    private void UpdateFreeCameraCrouch()
    {
        float targetCrouchY = isCrouching ? (crouchHeight - standHeight) : 0f;
        currentCrouchY = Mathf.Lerp(currentCrouchY, targetCrouchY, 1f - Mathf.Exp(-crouchLerpSpeed * Time.deltaTime));
    }

    // 自由相机蹲下：蹲下只是视觉下移，直接改相机 Transform 的 Y，完全绕开 CharacterController。
    // 之前让 CC 参与（Move/改 center/重力）会和视觉偏移互相打架，导致蹲下后站不起来、越弄越诡异。
    // 这里用纯 Transform 平移，简单可靠。
    private void ApplyVisualOffset()
    {
        float newOffset = bobOffsetY + currentCrouchY;
        float delta = newOffset - appliedVisualOffsetY;

        if (Mathf.Abs(delta) > 0.0001f)
        {
            Vector3 p = transform.position;
            p.y += delta;
            transform.position = p;
            appliedVisualOffsetY = newOffset;
        }
    }
    #endregion

    #region LateUpdate 相机跟随
    private void LateUpdate()
    {
        if (!_isBound) return;

        if (followTarget == null)
        {
            SetBindFollow(false);
            return;
        }

        // 头骨的俯仰在 LateUpdate 再写一次，确保不会被 Animator 的 Update 覆盖。
        if (_writeTarget != null && _writeTarget != _yawBase)
            _writeTarget.localRotation = Quaternion.Euler(pitch, 0f, 0f);

        Transform pose = _writeTarget != null ? _writeTarget : followTarget;

        // 相机朝向只由 yaw/pitch 决定，不再直接吃头部骨骼的旋转。
        // 这样即使 Animator 在 Update 之后又写了头骨，低头/抬头也不会被动画覆盖。
        Quaternion camRot = Quaternion.Euler(pitch, yaw, 0f);

        // 第三人称：缩放值决定偏移量。0=完全第一人称，1=最远第三人称。
        Vector3 thirdOffset = Vector3.zero;
        if (allowThirdPerson && _zoomSmoothed > 0.0001f)
        {
            thirdOffset = thirdPersonOffset * _zoomSmoothed;
        }

        Vector3 camPos = pose.position + camRot * (followLocalOffset + thirdOffset);
        transform.SetPositionAndRotation(camPos, camRot);

        // 绑定模式清空相机视觉偏移
        appliedVisualOffsetY = 0f;
        bobOffsetY = 0f;
        currentCrouchY = 0f;
        Velocity = Vector3.zero;
    }
    #endregion
}
