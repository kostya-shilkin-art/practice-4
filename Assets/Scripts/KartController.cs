using UnityEngine;
using UnityEngine.InputSystem;

[RequireComponent(typeof(Rigidbody))]
public class KartController : MonoBehaviour
{
    [Header("Configuration")]
    [SerializeField] private bool _import = false;
    [SerializeField] private KartConfig _kartConfig;

    [Header("References")]
    [SerializeField] private KartEngine _engine;
    [SerializeField] private KartSuspension _suspension;

    [Header("Wheel Transforms")]
    [SerializeField] private Transform _frontLeftWheel;
    [SerializeField] private Transform _frontRightWheel;
    [SerializeField] private Transform _rearLeftWheel;
    [SerializeField] private Transform _rearRightWheel;

    [Header("Input")]
    [SerializeField] private InputActionAsset _playerInput;

    [Header("Physics")]
    [SerializeField] private Transform _centerOfMass;
    [SerializeField] private Transform _rearWingPosition;

    private Rigidbody _rigidbody;
    private InputAction _moveAction;

    private float _throttleInput;
    private float _steerInput;
    private bool _handbrakePressed;

    private float _currentDragForce;
    private float _currentDownforce;
    private float _currentGroundEffectForce;

    private Quaternion _flInitRot;
    private Quaternion _frInitRot;

    public KartConfig Config => _kartConfig;

    private void Awake()
    {
        _playerInput.Enable();
        _rigidbody = GetComponent<Rigidbody>();

        if (_engine == null) _engine = GetComponent<KartEngine>();
        if (_suspension == null) _suspension = GetComponent<KartSuspension>();

        var map = _playerInput.FindActionMap("Kart");
        _moveAction = map.FindAction("Move");

        if (_centerOfMass != null)
            _rigidbody.centerOfMass = _centerOfMass.localPosition;

        _flInitRot = _frontLeftWheel.localRotation;
        _frInitRot = _frontRightWheel.localRotation;

        if (_import && _kartConfig != null)
        {
            _rigidbody.mass = _kartConfig.mass;
        }
    }

    private void OnDisable()
    {
        _playerInput.Disable();
    }

    private void Update()
    {
        Vector2 move = _moveAction.ReadValue<Vector2>();
        _steerInput = move.x;
        _throttleInput = move.y;
        _handbrakePressed = Input.GetKey(KeyCode.Space);

        UpdateVisuals();
    }

    private void UpdateVisuals()
    {
        float steerAngle = _kartConfig.maxSteerAngle * _steerInput;
        Quaternion steerRot = Quaternion.Euler(0, steerAngle, 0);
        _frontLeftWheel.localRotation = _flInitRot * steerRot;
        _frontRightWheel.localRotation = _frInitRot * steerRot;

        ApplyWheelVisualPos(_frontLeftWheel, _suspension.isFLGrounded, _suspension.flHit);
        ApplyWheelVisualPos(_frontRightWheel, _suspension.isFRGrounded, _suspension.frHit);
        ApplyWheelVisualPos(_rearLeftWheel, _suspension.isRLGrounded, _suspension.rlHit);
        ApplyWheelVisualPos(_rearRightWheel, _suspension.isRRGrounded, _suspension.rrHit);
    }

    private void ApplyWheelVisualPos(Transform anchor, bool isGrounded, RaycastHit hit)
    {
        if (anchor.childCount == 0) return;
        Transform visualWheel = anchor.GetChild(0);

        Vector3 targetWorldPosition;

        if (isGrounded)
        {
            targetWorldPosition = hit.point + (transform.up * _kartConfig.wheelRadius);
        }
        else
        {
            targetWorldPosition = anchor.position - (anchor.up * _kartConfig.suspensionRestLength);
        }

        Vector3 targetLocalPos = anchor.InverseTransformPoint(targetWorldPosition);

        float targetY = targetLocalPos.y;

        Vector3 currentLocal = visualWheel.localPosition;
        float smoothY = Mathf.Lerp(currentLocal.y, targetY, Time.deltaTime * 40f);


        visualWheel.localPosition = new Vector3(0, smoothY, 0);


    }

    private void FixedUpdate()
    {
        float dt = Time.fixedDeltaTime;
        float forwardSpeed = Vector3.Dot(_rigidbody.linearVelocity, transform.forward);
        float absSpeed = Mathf.Abs(forwardSpeed);

        ApplyAerodynamics(absSpeed);


        float engineInput = Mathf.Abs(_throttleInput);
        if (forwardSpeed < -1f && _throttleInput > 0) engineInput = _throttleInput;

        float engineTorque = _engine.Simulate(engineInput, absSpeed, dt);
        float wheelTorque = (engineTorque * _kartConfig.gearRatio * 0.9f) / 2f;

        ProcessWheel(_frontLeftWheel, 0f, forwardSpeed, _suspension.isFLGrounded, _suspension.flHit, true, false);
        ProcessWheel(_frontRightWheel, 0f, forwardSpeed, _suspension.isFRGrounded, _suspension.frHit, true, false);
        ProcessWheel(_rearLeftWheel, wheelTorque, forwardSpeed, _suspension.isRLGrounded, _suspension.rlHit, false, true);
        ProcessWheel(_rearRightWheel, wheelTorque, forwardSpeed, _suspension.isRRGrounded, _suspension.rrHit, false, true);
    }

    private void ApplyAerodynamics(float speedMs)
    {
        float speedSq = speedMs * speedMs;
        if (speedSq < 0.1f)
        {
            _currentDragForce = 0;
            _currentDownforce = 0;
            _currentGroundEffectForce = 0;
            return;
        }

        float dragForce = 0.5f * _kartConfig.airDensity * _kartConfig.dragCoefficient * _kartConfig.frontalArea * speedSq;
        _rigidbody.AddForce(-_rigidbody.linearVelocity.normalized * dragForce, ForceMode.Force);
        _currentDragForce = dragForce;

        float liftForce = 0.5f * _kartConfig.airDensity * _kartConfig.wingLiftCoefficient * _kartConfig.wingArea * speedSq;
        Vector3 downforcePos = _rearWingPosition != null ? _rearWingPosition.position : (_rearLeftWheel.position + _rearRightWheel.position) * 0.5f;
        _rigidbody.AddForceAtPosition(-transform.up * liftForce, downforcePos, ForceMode.Force);
        _currentDownforce = liftForce;

        if (_suspension.isFLGrounded || _suspension.isFRGrounded || _suspension.isRLGrounded || _suspension.isRRGrounded)
        {
            float avgDist = 0f;
            int count = 0;
            if (_suspension.isFLGrounded) { avgDist += _suspension.flHit.distance; count++; }
            if (_suspension.isFRGrounded) { avgDist += _suspension.frHit.distance; count++; }
            if (_suspension.isRLGrounded) { avgDist += _suspension.rlHit.distance; count++; }
            if (_suspension.isRRGrounded) { avgDist += _suspension.rrHit.distance; count++; }

            if (count > 0) avgDist /= count;

            if (avgDist < _kartConfig.maxGroundEffectDist && avgDist > 0.05f)
            {
                float geForce = _kartConfig.groundEffectFactor / avgDist;
                _rigidbody.AddForce(-transform.up * geForce, ForceMode.Force);
                _currentGroundEffectForce = geForce;
            }
            else
            {
                _currentGroundEffectForce = 0f;
            }
        }
    }

    private void ProcessWheel(Transform wheelTr, float driveTorque, float forwardSpeed, bool isGrounded, RaycastHit hit, bool isSteer, bool isDrive)
    {
        if (!isGrounded) return;

        float normalForce = _kartConfig.mass * 9.81f / 4f;
        ApplyTireForces(wheelTr, hit, driveTorque, normalForce, forwardSpeed, isSteer, isDrive);
    }

    private void ApplyTireForces(Transform wheelTr, RaycastHit hit, float driveTorque, float normalForce, float forwardSpeed, bool isSteer, bool isDrive)
    {
        Vector3 pointVel = _rigidbody.GetPointVelocity(wheelTr.position);
        Vector3 velProjected = Vector3.ProjectOnPlane(pointVel, hit.normal);
        Vector3 wheelForward = wheelTr.forward;
        Vector3 wheelRight = wheelTr.right;

        float vLong = Vector3.Dot(velProjected, wheelForward);
        float vLat = Vector3.Dot(velProjected, wheelRight);
        float absSpeed = velProjected.magnitude;

        if (absSpeed < 0.1f && Mathf.Abs(_throttleInput) < 0.05f)
        {
            Vector3 stopForce = -velProjected * 500f * _rigidbody.mass * Time.fixedDeltaTime;
            _rigidbody.AddForceAtPosition(stopForce, hit.point, ForceMode.Force);
            return;
        }


        float speedFactor = Mathf.Clamp01(absSpeed / 1.0f);
        float currentLatStiffness = _kartConfig.lateralStiffness * speedFactor;

        if (_handbrakePressed && !isSteer) currentLatStiffness *= 0.1f;

        float fy = -vLat * currentLatStiffness;
        float fx = 0f;

        fx -= Mathf.Sign(vLong) * _kartConfig.rollingResistance;

        if (isDrive)
        {
            float safeRadius = Mathf.Max(_kartConfig.wheelRadius, 0.01f);
            float availableForce = driveTorque / safeRadius;

            bool isGoingForward = forwardSpeed > 0.5f;
            bool isGoingBackward = forwardSpeed < -0.5f;

            if (isGoingForward)
            {
                if (_throttleInput > 0) fx += availableForce;
                else if (_throttleInput < 0) fx -= 2500f;
            }
            else if (isGoingBackward)
            {
                if (_throttleInput < 0) fx -= availableForce;
                else if (_throttleInput > 0) fx += 2500f;
            }
            else
            {
                if (_throttleInput > 0) fx += availableForce;
                else if (_throttleInput < 0) fx -= availableForce;
            }
        }

        if (_handbrakePressed && !isSteer)
        {
            fx += (vLong > 0 ? -1f : 1f) * 2000f;
        }

        float maxFriction = normalForce * _kartConfig.frictionCoefficient;
        Vector2 combinedForce = new Vector2(fx, fy);

        if (combinedForce.magnitude > maxFriction)
        {
            combinedForce = combinedForce.normalized * maxFriction;
            fx = combinedForce.x;
            fy = combinedForce.y;
        }

        Vector3 finalForce = (wheelForward * fx) + (wheelRight * fy);
        _rigidbody.AddForceAtPosition(finalForce, hit.point, ForceMode.Force);
    }

    private void OnGUI()
    {
        // Настройка визуальных стилей для нового UI
        GUI.backgroundColor = new Color(0.1f, 0.12f, 0.15f, 0.95f);

        GUIStyle titleStyle = new GUIStyle(GUI.skin.box)
        {
            alignment = TextAnchor.MiddleCenter,
            fontSize = 15,
            fontStyle = FontStyle.Bold
        };
        titleStyle.normal.textColor = new Color(0.3f, 0.8f, 1f);

        GUIStyle headerStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 13,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleCenter
        };
        headerStyle.normal.textColor = new Color(1f, 0.7f, 0.2f);

        GUIStyle keyStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 12,
            alignment = TextAnchor.MiddleLeft
        };
        keyStyle.normal.textColor = new Color(0.7f, 0.7f, 0.7f);

        GUIStyle valStyle = new GUIStyle(GUI.skin.label)
        {
            fontSize = 12,
            fontStyle = FontStyle.Bold,
            alignment = TextAnchor.MiddleRight
        };
        valStyle.normal.textColor = Color.white;

        // Позиционируем панель справа
        float width = 340;
        float height = 480;
        Rect panelRect = new Rect(Screen.width - width - 20, 20, width, height);

        GUILayout.BeginArea(panelRect, GUI.skin.box);
        GUILayout.Space(5);

        GUILayout.Label("LIVE TELEMETRY SYSTEM", titleStyle);
        GUILayout.Space(10);

        // --- Блок 1: Общие метрики ---
        GUILayout.BeginVertical(GUI.skin.box);

        float speedMs = _rigidbody.linearVelocity.magnitude;

        GUILayout.BeginHorizontal();
        GUILayout.Label("Speed (km/h)", keyStyle);
        GUILayout.Label($"{speedMs * 3.6f:F1}", valStyle);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Engine RPM", keyStyle);
        GUILayout.Label($"{_engine.CurrentRpm:F0} / {_kartConfig.maxRpm:F0}", valStyle);
        GUILayout.EndHorizontal();


        GUILayout.BeginHorizontal();
        GUILayout.Label("Center of Mass (Y)", keyStyle);
        GUILayout.Label($"{_rigidbody.worldCenterOfMass.y:F2} m", valStyle);
        GUILayout.EndHorizontal();

        GUILayout.EndVertical();
        GUILayout.Space(5);

        // --- Блок 2: Аэродинамика ---
        GUILayout.BeginVertical(GUI.skin.box);

        GUILayout.BeginHorizontal();
        GUILayout.Label("Drag Force", keyStyle);
        GUILayout.Label($"{_currentDragForce:F1} N", valStyle);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Downforce", keyStyle);
        GUILayout.Label($"{_currentDownforce:F1} N", valStyle);
        GUILayout.EndHorizontal();

        GUILayout.BeginHorizontal();
        GUILayout.Label("Ground Effect", keyStyle);
        GUILayout.Label($"{_currentGroundEffectForce:F1} N", valStyle);
        GUILayout.EndHorizontal();

        GUILayout.EndVertical();
        GUILayout.Space(15);

        // --- Блок 3: Подвеска (Сетка 2x2) ---
        GUILayout.Label("WHEEL & SUSPENSION DATA", headerStyle);
        GUILayout.Space(5);

        float flForce = _suspension.lastFLcompression * _kartConfig.springStiffness;
        float frForce = _suspension.lastFRcompression * _kartConfig.springStiffness;
        float rlForce = _suspension.lastRLcompression * _kartConfig.springStiffness;
        float rrForce = _suspension.lastRRcompression * _kartConfig.springStiffness;

        GUILayout.BeginHorizontal();

        // Левая колонка (FL, RL)
        GUILayout.BeginVertical();

        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label("FRONT LEFT", headerStyle);
        GUILayout.BeginHorizontal(); GUILayout.Label("Comp:", keyStyle); GUILayout.Label($"{_suspension.lastFLcompression:F3}", valStyle); GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal(); GUILayout.Label("Force:", keyStyle); GUILayout.Label($"{flForce:F0}", valStyle); GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal(); GUILayout.Label("Dist:", keyStyle); GUILayout.Label(_suspension.isFLGrounded ? $"{_suspension.flHit.distance:F3}" : "AIR", valStyle); GUILayout.EndHorizontal();
        GUILayout.EndVertical();

        GUILayout.Space(5);

        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label("REAR LEFT", headerStyle);
        GUILayout.BeginHorizontal(); GUILayout.Label("Comp:", keyStyle); GUILayout.Label($"{_suspension.lastRLcompression:F3}", valStyle); GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal(); GUILayout.Label("Force:", keyStyle); GUILayout.Label($"{rlForce:F0}", valStyle); GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal(); GUILayout.Label("Dist:", keyStyle); GUILayout.Label(_suspension.isRLGrounded ? $"{_suspension.rlHit.distance:F3}" : "AIR", valStyle); GUILayout.EndHorizontal();
        GUILayout.EndVertical();

        GUILayout.EndVertical();

        GUILayout.Space(5);

        // Правая колонка (FR, RR)
        GUILayout.BeginVertical();

        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label("FRONT RIGHT", headerStyle);
        GUILayout.BeginHorizontal(); GUILayout.Label("Comp:", keyStyle); GUILayout.Label($"{_suspension.lastFRcompression:F3}", valStyle); GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal(); GUILayout.Label("Force:", keyStyle); GUILayout.Label($"{frForce:F0}", valStyle); GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal(); GUILayout.Label("Dist:", keyStyle); GUILayout.Label(_suspension.isFRGrounded ? $"{_suspension.frHit.distance:F3}" : "AIR", valStyle); GUILayout.EndHorizontal();
        GUILayout.EndVertical();

        GUILayout.Space(5);


        GUILayout.BeginVertical(GUI.skin.box);
        GUILayout.Label("REAR RIGHT", headerStyle);
        GUILayout.BeginHorizontal(); GUILayout.Label("Comp:", keyStyle); GUILayout.Label($"{_suspension.lastRRcompression:F3}", valStyle); GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal(); GUILayout.Label("Force:", keyStyle); GUILayout.Label($"{rrForce:F0}", valStyle); GUILayout.EndHorizontal();
        GUILayout.BeginHorizontal(); GUILayout.Label("Dist:", keyStyle); GUILayout.Label(_suspension.isRRGrounded ? $"{_suspension.rrHit.distance:F3}" : "AIR", valStyle); GUILayout.EndHorizontal();
        GUILayout.EndVertical();

        GUILayout.EndVertical();

        GUILayout.EndHorizontal();

        GUILayout.EndArea();
    }
}
