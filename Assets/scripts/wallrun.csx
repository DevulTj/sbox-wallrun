using Sandbox.Movement;

/// <summary>
/// What the player is doing, for the readout and for tests.
/// </summary>
enum WallrunState
{
	Ground,
	Air,
	Slide,
	WallRun,
	Mantle,
	Hang
}

/// <summary>
/// Gives every player the wallrun move mode, and the ones you control its effects. Nothing to place, no tool: while the addon is
/// loaded, movement is taken over.
/// </summary>
class WallrunSystem : GameObjectSystem
{
	public WallrunSystem( Scene scene ) : base( scene )
	{
		Listen( GameObjectSystem.Stage.StartUpdate, 0, Tick, "Wallrun" );
	}

	WallrunSettings _settings;

	void Tick()
	{
		// The host makes the shared settings; everyone else finds them once they arrive.
		if ( !_settings.IsValid() )
		{
			foreach ( var found in Scene.GetAllComponents<WallrunSettings>() ) _settings = found;

			if ( !_settings.IsValid() && Networking.IsHost && !Scene.IsEditor )
			{
				var holder = new GameObject( true, "Wallrun Settings" );
				_settings = holder.AddComponent<WallrunSettings>();
				holder.NetworkSpawn( true, null );
			}
		}

		foreach ( var controller in Scene.GetAllComponents<PlayerController>() )
		{
			// Other players get the move mode too. It moves nothing for them; it only poses their body.
			var move = controller.GameObject.GetComponent<WallrunMove>();
			if ( !move.IsValid() ) move = controller.GameObject.AddComponent<WallrunMove>();
			move.Settings = _settings;

			if ( controller.IsProxy ) continue;

			if ( !controller.GameObject.GetComponent<WallrunFx>().IsValid() )
			{
				controller.GameObject.AddComponent<WallrunFx>();
			}
		}
	}
}

/// <summary>
/// Pilot-style movement: sprinting, sliding and slide-hopping, a double jump, lurch, wall running,
/// wall jumps and mantling. It replaces the walk mode. Noclip, ladders, water and seats still take
/// over when they apply.
/// </summary>
[Title( "Wallrun Movement" )]
class WallrunMove : MoveModeWalk, Local.IPlayerEvents
{
	// ---------------------------------------------------------------------------------------------
	// Numbers. Units are inches and seconds.
	//
	// Most of these follow a working pilot controller a friend built for this engine, which was tuned
	// by feel. A few are from the source game's pilot settings files, marked "settings". The hard
	// landing is this addon's own.
	//
	// Every speed, acceleration and height is multiplied by SpeedScale when used, and gravity with
	// them, so the movement keeps its shape and timing and simply covers more ground.
	// ---------------------------------------------------------------------------------------------

	// Ground
	const float StandSpeed = 173.5f;
	const float SprintSpeed = 260f;
	const float CrouchSpeed = 80f;

	// Air
	const float PilotGravity = 600f;
	const float JumpHeight = 60f;
	const float DoubleJumpHeight = 60f;
	const float DoubleJumpRedirect = 0.6f;   // how far a double jump turns you toward your input
	const float AirSpeed = 60f;              // the most air control adds in any one direction
	const float AirAccel = 100f;
	const float CoyoteTime = 0.12f;          // you can still jump this long after running off an edge
	const float JumpBufferTime = 0.12f;      // a jump pressed this early still counts

	// Lurch: a new movement key just after a jump bends your momentum toward it.
	const float LurchWindow = 0.2f;
	const float LurchStrength = 0.8f;
	const float LurchSpeedLoss = 0.3f;
	const float TapStrafeStrength = 0.35f;   // the weaker turn a new key gives later in the air

	// Slide
	const float SlideStartSpeed = 200f;
	const float SlideEndSpeed = 120f;
	const float SlideBoost = 110f;
	const float SlideBoostCooldown = 2f;
	const float SlideBoostMaxSpeed = 380f;   // the boost never takes you past this
	const float SlideFriction = 0.75f;
	const float SlideFrictionStart = 0.08f;  // nearly frictionless at first, so slide hops keep speed
	const float SlideFrictionRampTime = 0.5f;
	const float SlideHopBoost = 30f;         // a small kick each time you land straight into a slide
	const float SlideHopMaxSpeed = 560f;
	const float SlideDownhillFriction = 0.1f;
	const float SlideSlopeMaxSpeed = 700f;
	const float SlideSlopeGravity = 1.1f;

	// Wall run
	const float WallrunSpeed = 355f;
	const float WallrunAccel = 450f;
	const float WallrunOverspeedDecay = 0.35f;
	const float WallrunMinStartSpeed = 90f;
	const float WallrunMaxTime = 1.75f;      // settings
	const float WallrunNoGravityTime = 0.3f;
	const float WallrunGravityStart = 0.1f;
	const float WallrunGravityEnd = 0.65f;
	const float WallrunMaxUpSpeed = 160f;
	const float WallrunStartLift = 70f;
	const float WallrunMaxFallSpeed = 220f;
	const float WallrunReach = 10f;
	const float WallrunMinHeight = 16f;
	const float WallrunStick = 30f;
	const float WallJumpPushOff = 230f;
	const float WallJumpHeight = 56f;
	const float WallJumpRedirect = 0.5f;
	const float WallJumpCoyoteTime = 0.18f;  // a jump just after leaving a wall is still a wall jump
	const float WallSlideSpeed = 260f;       // out of time on a wall, you slide down it this fast
	const float WallSlideFriction = 2.5f;
	const float WallReattachDelay = 0.2f;
	const float WallrunBumpDepth = 24f;      // things sticking out of a wall up to this far are run past
	const float WallrunBumpLookTime = 0.15f; // how far ahead to look for them, in seconds of travel
	const float WallrunBumpSpeed = 600f;     // how fast you ease out round one and back in
	const float WallrunCornerLookahead = 4f;
	const float WallrunTurnMaxStep = 20f;    // a wall bending more than this in one step is a corner, not a curve
	const float WallrunTurnRate = 6f;        // how quickly the view follows a curve or corner

	// Mantle
	const float MantleReach = 20f;
	const float MantleMinHeight = 18f;
	const float MantleMaxHeight = 88f;
	const float MantleTime = 0.32f;
	const float MantleExitSpeed = 160f;
	const float HangJumpBack = 340f;         // how hard a jump kicks you back off a ledge you hang from
	const float HangEyeHeight = 64f;         // a ledge about this far above your feet can be caught by the hands

	// Hard landing (this addon's own)
	const float ImpactSpeed = 380f;          // settings: landing faster than this is a hard landing
	const float HardLandingTime = 0.45f;     // seconds you cannot move after one
	const float HardLandingDip = 12f;

	// View
	const float SprintFovAdd = 4f;
	const float SlideFovAdd = 5f;
	const float SpeedFovAdd = 8f;
	const float SpeedFovMinSpeed = 300f;
	const float SpeedFovMaxSpeed = 650f;
	const float FovLerpRate = 8f;
	const float WallrunTilt = 14f;
	const float SlideTilt = 3f;
	const float TiltLerpRate = 9f;
	const float AnticipateTime = 0.4f;
	const float AnticipateTilt = 0.85f;
	const float AnticipateGun = 0.6f;
	const float LandDipScale = 0.02f;
	const float LandDipMax = 10f;
	const float LandRecover = 9f;
	const float DoubleJumpFovPulse = 5f;
	const float WallJumpRollKick = 5f;

	// Body, as others see it and in third person
	const float WallrunBodyLean = 32f;       // degrees the body tips away from the wall, feet toward it
	const float WallrunBodyPivot = 38f;      // height of the hips, which the lean turns about
	const float WallrunFootGap = 3f;         // how far the soles stay off the wall
	const float WallrunBodyTurnRate = 12f;   // how quickly the body turns to face along the wall
	const float BodyLeanRate = 6f;
	const float BodySlideRate = 80f;         // how fast the body shifts to put its soles on the wall
	const float AnticipateBody = 0.7f;       // how much of the lean a coming wall run gives

	// Gun
	const float SlideGunRoll = 24f;
	const float WallrunGunRoll = 16f;

	/// <summary>
	/// Multiplies every speed, acceleration and height, and gravity with them. Follows the server's setting.
	/// </summary>
	public float SpeedScale { get; set; } = 1.5f;

	/// <summary>
	/// The server's settings, handed over by the system once they exist. Until then everything is at its default.
	/// </summary>
	public WallrunSettings Settings { get; set; }

	/// <summary>
	/// What the player is doing right now.
	/// </summary>
	public WallrunState State { get; set; }

	/// <summary>
	/// Horizontal speed in inches per second.
	/// </summary>
	public float Speed { get; set; }

	/// <summary>
	/// Seconds spent on the current wall.
	/// </summary>
	public float WallTime { get; set; }

	/// <summary>
	/// On a wall but out of time or speed: clinging and sliding down it.
	/// </summary>
	public bool WallSliding { get; set; }

	public bool CanDoubleJump { get; set; }

	/// <summary>
	/// Seconds left before you can move again after a hard landing.
	/// </summary>
	public float Stun { get; set; }

	/// <summary>
	/// How many times the game has asked this for camera changes. For checking the hook is live.
	/// </summary>
	public int CameraCalls { get; set; }

	// Running totals of things that happened. Sounds and effects watch these for changes.
	public int Jumps { get; set; }
	public int DoubleJumps { get; set; }
	public int WallJumps { get; set; }
	public int Lands { get; set; }
	public int HardLands { get; set; }
	public int SlideStarts { get; set; }
	public int WallStarts { get; set; }
	public int Mantles { get; set; }
	public int Hangs { get; set; }

	/// <summary>
	/// How fast the last landing was, straight down.
	/// </summary>
	public float LandSpeed { get; set; }

	/// <summary>
	/// The wall being run on, or the last one. Points away from the wall.
	/// </summary>
	public Vector3 WallNormal { get; set; }

	/// <summary>
	/// How close a wall run is, from 0 (nothing coming) to 1 (about to touch). The view leans in by this much.
	/// </summary>
	public float Anticipation { get; set; }

	/// <summary>
	/// The speed scale in use, so effects can judge speeds against the unscaled numbers.
	/// </summary>
	public float Scale => SpeedScale;

	Vector3 _wallNormal;
	Vector3 _wallTangent;
	Vector3 _lastWallNormal;
	Vector3 _lastWallPoint;
	bool _lastWallLocked;
	bool _wallJumpCoyote;
	float _sinceWall = 99f;
	float _sinceJump = 99f;
	float _sinceJumpPressed = 99f;
	float _sinceSlideBoost = 99f;
	float _stateTime;
	bool _lurchQueued;
	bool _wasGrounded = true;
	float _fallSpeed;
	float _stun;
	float _wallGap;
	float _wallGapTarget;
	float _wallBase;
	float _turnPending;
	bool _slideQueued;
	bool _engineJumped;
	float _sinceHang = 99f;
	Vector3 _hangPoint;
	Vector3 _hangDirection;
	float _hangLedge;
	float _mantleExit;
	float _mantleTarget;
	float _mantleClimbSpeed;
	float _mantleTime;
	Vector3 _mantleDirection;

	// View state
	float _roll;
	Vector3 _leanNormal;
	Vector3 _comingNormal;
	float _rollKick;
	float _fovAdd;
	float _fovPulse;
	float _landDip;
	float _slideBlend;
	float _wallBlend;

	// Other players: where they were last frame, and the velocity worked out from it
	Vector3 _proxyLast;
	bool _proxyLastKnown;
	Vector3 _proxyVelocity;

	// The server's settings as last read
	bool _optMovement = true;
	bool _optFallDamage;
	bool _optWallRun = true;
	float _optWallTime = 1f;
	bool _optSameWall = true;
	bool _optDoubleJump = true;
	bool _optMantle = true;
	bool _optSlide = true;
	bool _optHardLanding = true;

	// Body state
	Rotation _bodyFacing;
	bool _bodyFacingKnown;
	Vector3 _bodyLean;
	float _bodySlide;
	float _wallDistance;

	float _savedWalk;
	float _savedRun;
	float _savedDuck;
	float _savedJump;
	float _savedGravityScale;
	float _savedCoyote;
	float _savedAirAccel;
	float _savedAirCap;
	float _gravityScale = 1f;

	// The engine's fall tracking is what raises the landing event fall damage listens to. Landings here
	// are tracked in AddVelocity, so turning it off only loses the damage and the engine's landing footsteps.
	public override bool AllowFalling => _optFallDamage;

	public override int Score( PlayerController controller )
	{
		// Asked every step on every machine, before anything else here runs: the place to pick up the settings.
		ReadSettings();

		// Above the walk mode (0) and a parked seat (-1); below swimming (10), ladders (15) and noclip (1000).
		// Switched off, it scores below the walk mode and normal movement takes over.
		return _optMovement ? 1 : -100;
	}

	void ReadSettings()
	{
		var settings = Settings;
		if ( !settings.IsValid() ) return;

		_optMovement = settings.Movement;
		_optFallDamage = settings.FallDamage;
		_optWallRun = settings.WallRun;
		_optWallTime = settings.WallRunTime;
		_optSameWall = settings.SameWallLock;
		_optDoubleJump = settings.DoubleJump;
		_optMantle = settings.Mantle;
		_optSlide = settings.Slide;
		_optHardLanding = settings.HardLanding;
		SpeedScale = settings.SpeedScale;
	}

	public override void OnModeBegin()
	{
		base.OnModeBegin();

		// Someone else's player: their own game moves them. Nothing of theirs to change here.
		if ( IsProxy )
		{
			SetState( WallrunState.Air );
			return;
		}

		_savedWalk = Controller.WalkSpeed;
		_savedRun = Controller.RunSpeed;
		_savedDuck = Controller.DuckedSpeed;
		_savedJump = Controller.JumpSpeed;
		_savedCoyote = Controller.CoyoteTime;
		_savedGravityScale = Controller.Body.GravityScale;
		_savedAirAccel = AirAcceleration;
		_savedAirCap = AirSpeedCap;

		ApplySpeeds();
		SetState( WallrunState.Air );
		CanDoubleJump = true;
	}

	public override void OnModeEnd( MoveMode next )
	{
		// Stand the body back up: nothing else will once this mode stops posing it.
		if ( _bodyFacingKnown && Controller.Renderer.IsValid() ) Controller.Renderer.WorldRotation = _bodyFacing;
		_bodyLean = Vector3.Zero;
		_bodySlide = 0f;
		WallSliding = false;
		SetState( WallrunState.Air );

		if ( IsProxy )
		{
			base.OnModeEnd( next );
			return;
		}

		Controller.WalkSpeed = _savedWalk;
		Controller.RunSpeed = _savedRun;
		Controller.DuckedSpeed = _savedDuck;
		Controller.JumpSpeed = _savedJump;
		Controller.CoyoteTime = _savedCoyote;
		Controller.Body.GravityScale = _savedGravityScale;
		AirAcceleration = _savedAirAccel;
		AirSpeedCap = _savedAirCap;

		base.OnModeEnd( next );
	}

	float S( float value )
	{
		return value * SpeedScale;
	}

	float Gravity()
	{
		return S( PilotGravity );
	}

	float JumpSpeedFor( float height )
	{
		return MathF.Sqrt( 2f * Gravity() * S( height ) );
	}

	/// <summary>
	/// Sets the controller's speeds and air control, and the gravity scale that gives pilot gravity in this world.
	/// Run every step, so a changed SpeedScale takes effect at once.
	/// </summary>
	void ApplySpeeds()
	{
		Controller.WalkSpeed = S( StandSpeed );
		Controller.RunSpeed = S( SprintSpeed );
		Controller.DuckedSpeed = S( CrouchSpeed );
		Controller.CoyoteTime = CoyoteTime;
		Controller.JumpSpeed = JumpSpeedFor( JumpHeight );

		AirAcceleration = AirAccel;
		AirSpeedCap = S( AirSpeed );

		_gravityScale = Gravity() / MathF.Max( 1f, Scene.PhysicsWorld.Gravity.Length );
	}

	void SetState( WallrunState state )
	{
		if ( State != state ) _stateTime = 0f;
		State = state;
	}

	float Approach( float value, float target, float amount )
	{
		if ( value < target ) return MathF.Min( value + amount, target );
		return MathF.Max( value - amount, target );
	}

	float Clamp01( float value )
	{
		return MathF.Max( 0f, MathF.Min( 1f, value ) );
	}

	Vector3 Flat( Vector3 value )
	{
		return new Vector3( value.x, value.y, 0f );
	}

	/// <summary>
	/// Source-style friction: lose a fraction of your speed each second.
	/// </summary>
	Vector3 Drag( Vector3 velocity, float friction, float delta )
	{
		float speed = velocity.Length;
		if ( speed < 0.1f ) return Vector3.Zero;
		float left = MathF.Max( speed - speed * friction * delta, 0f );
		return velocity * ( left / speed );
	}

	SceneTraceResult Probe( Vector3 from, Vector3 to )
	{
		return Scene.Trace.Ray( from, to ).IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger" ).Run();
	}

	Vector3 WishDirection()
	{
		var wish = Flat( Controller.WishVelocity );
		return wish.Length > 1f ? wish.Normal : Vector3.Zero;
	}

	bool WantsJump()
	{
		return _sinceJumpPressed <= JumpBufferTime;
	}

	/// <summary>
	/// The engine made a ground jump.
	/// </summary>
	public override void OnJump()
	{
		base.OnJump();
		_sinceJumpPressed = 99f;
		_sinceJump = 0f;
		_engineJumped = true;
		Jumps++;
	}

	public override void AddVelocity()
	{
		var body = Controller.Body;
		if ( !body.MotionEnabled ) return;

		ApplySpeeds();

		float delta = Time.Delta;
		_stateTime += delta;
		_sinceWall += delta;
		_sinceJump += delta;
		_sinceJumpPressed += delta;
		_sinceSlideBoost += delta;
		_sinceHang += delta;
		bool crouchPressed = Input.Pressed( Controller.DuckButton );
		bool crouchDown = Input.Down( Controller.DuckButton );
		// The engine makes ground jumps before this runs, on the same press. That press is spent:
		// counting it again here would fire a double jump a moment later.
		if ( Input.Pressed( "Jump" ) && !_engineJumped ) _sinceJumpPressed = 0f;
		_engineJumped = false;
		if ( Input.Pressed( "Forward" ) || Input.Pressed( "Backward" ) || Input.Pressed( "Left" ) || Input.Pressed( "Right" ) ) _lurchQueued = true;

		Speed = Flat( body.Velocity ).Length;

		bool grounded = Controller.IsOnGround;
		if ( grounded )
		{
			if ( !_wasGrounded ) Land( _fallSpeed, crouchDown );
			CanDoubleJump = true;
			_lastWallLocked = false;
			_wallJumpCoyote = false;
			_fallSpeed = 0f;
			_lurchQueued = false;
		}
		else
		{
			_fallSpeed = MathF.Max( 0f, -body.Velocity.z );
		}
		_wasGrounded = grounded;

		_stun = MathF.Max( 0f, _stun - delta );
		Stun = _stun;

		if ( State == WallrunState.Mantle )
		{
			Climb( delta );
			return;
		}

		if ( State == WallrunState.Hang )
		{
			HangOn( delta, crouchPressed );
			return;
		}

		if ( State == WallrunState.WallRun )
		{
			RunOnWall( delta );
			return;
		}

		body.GravityScale = _gravityScale;

		if ( grounded )
		{
			if ( _stun > 0f )
			{
				// Winded: no steering and no jump until it passes. Friction brings you to a stop.
				SetState( WallrunState.Ground );
				Controller.WishVelocity = Vector3.Zero;
				Controller.JumpSpeed = 0f;
				base.AddVelocity();
				return;
			}

			// A jump pressed just before landing still counts. The engine only jumps on the press itself.
			if ( WantsJump() && _sinceJump > 0.05f )
			{
				body.Velocity = new Vector3( body.Velocity.x, body.Velocity.y, MathF.Max( body.Velocity.z, 0f ) + Controller.JumpSpeed );
				Controller.PreventGrounding( 0.1f );
				_sinceJumpPressed = 99f;
				_sinceJump = 0f;
				Jumps++;
				SetState( WallrunState.Air );
				base.AddVelocity();
				return;
			}

			if ( State != WallrunState.Slide && crouchPressed && Speed >= S( SlideStartSpeed ) )
			{
				StartSlide( false );
			}

			if ( State == WallrunState.Slide )
			{
				Slide( delta, crouchPressed );
				return;
			}

			SetState( WallrunState.Ground );
			base.AddVelocity();
			return;
		}

		SetState( WallrunState.Air );

		// Crouch tapped in the air: slide as soon as we land.
		if ( crouchPressed ) _slideQueued = true;

		if ( TryMantle() ) return;
		if ( TryHang() ) return;
		if ( TryCatchWall() ) return;

		if ( WantsJump() )
		{
			if ( _wallJumpCoyote && _sinceWall <= WallJumpCoyoteTime )
			{
				WallJump();
				return;
			}
			if ( _optDoubleJump && CanDoubleJump && _sinceJump > 0.05f )
			{
				DoubleJump();
			}
		}

		if ( _lurchQueued )
		{
			_lurchQueued = false;
			Lurch();
		}

		base.AddVelocity();
	}

	/// <summary>
	/// Touching down. A fast fall dips the view; a very fast one leaves you unable to move for a moment,
	/// unless you land crouched. Landing crouched at speed goes straight into a slide.
	/// </summary>
	void Land( float fallSpeed, bool crouchDown )
	{
		_landDip = MathF.Max( _landDip, MathF.Min( fallSpeed / SpeedScale * LandDipScale, LandDipMax ) );
		Lands++;
		LandSpeed = fallSpeed;

		bool wantsSlide = crouchDown || _slideQueued;
		_slideQueued = false;

		if ( wantsSlide )
		{
			if ( Speed >= S( SlideStartSpeed ) && !WantsJump() ) StartSlide( _sinceJump < 2f );
			return;
		}

		if ( _optHardLanding && fallSpeed >= S( ImpactSpeed ) )
		{
			_stun = HardLandingTime;
			_landDip = MathF.Max( _landDip, HardLandingDip );
			HardLands++;
		}
	}

	void StartSlide( bool fromHop )
	{
		if ( !_optSlide ) return;

		var body = Controller.Body;
		var flat = Flat( body.Velocity );
		float speed = flat.Length;
		if ( speed > 1f )
		{
			float boost = MathF.Min( S( SlideBoost ), S( SlideBoostMaxSpeed ) - speed );
			if ( _sinceSlideBoost >= SlideBoostCooldown && boost > 0f )
			{
				body.Velocity = body.Velocity + flat.Normal * boost;
				_sinceSlideBoost = 0f;
			}
			else if ( fromHop )
			{
				// Landing straight into a slide: a small kick every hop, so a rhythm builds speed.
				float hop = MathF.Min( S( SlideHopBoost ), S( SlideHopMaxSpeed ) - speed );
				if ( hop > 0f ) body.Velocity = body.Velocity + flat.Normal * hop;
			}
		}

		SlideStarts++;
		SetState( WallrunState.Slide );
	}

	/// <summary>
	/// Sliding: nearly frictionless at first, then normal slide friction. A slope adds or takes speed.
	/// There is no steering; the slide keeps the direction it started in.
	/// </summary>
	void Slide( float delta, bool crouchPressed )
	{
		// Stay low for the whole slide, whether or not crouch is still held.
		Controller.UpdateDucking( true );

		var body = Controller.Body;
		var normal = Controller.GroundNormal;
		var velocity = body.Velocity - Controller.GroundVelocity;

		var gravity = Vector3.Down * ( Gravity() * SlideSlopeGravity );
		var alongSlope = gravity - normal * Vector3.Dot( gravity, normal );
		velocity += alongSlope * delta;

		float ramp = Clamp01( _stateTime / SlideFrictionRampTime );
		float friction = SlideFrictionStart + ( SlideFriction - SlideFrictionStart ) * ramp * ramp;

		// Downhill, friction mostly lets go so the slope builds speed, up to a cap.
		var slopeDirection = Flat( alongSlope );
		var flat = Flat( velocity );
		bool downhill = normal.z < 0.995f && slopeDirection.Length > 1f && flat.Length > 1f
			&& Vector3.Dot( flat.Normal, slopeDirection.Normal ) > 0.3f;
		if ( downhill ) friction *= SlideDownhillFriction;

		flat = Drag( flat, friction, delta );
		if ( downhill && flat.Length > S( SlideSlopeMaxSpeed ) ) flat = flat.Normal * S( SlideSlopeMaxSpeed );

		// Follow the ground instead of launching off or digging into it.
		velocity = flat;
		if ( normal.z > 0.01f )
		{
			velocity -= Vector3.Up * ( Vector3.Dot( velocity, normal ) / normal.z );
		}

		body.Velocity = velocity + Controller.GroundVelocity;
		Speed = flat.Length;

		// The slide latches: releasing crouch does not end it. A second press cancels it, a jump
		// leaves it, and otherwise it runs until it is too slow.
		bool cancelled = crouchPressed && _stateTime > 0.05f;
		if ( cancelled || Speed < S( SlideEndSpeed ) )
		{
			SetState( WallrunState.Ground );
		}
	}

	/// <summary>
	/// A second jump in the air. It turns you toward where you are steering and never costs speed.
	/// </summary>
	void DoubleJump()
	{
		var body = Controller.Body;
		var velocity = body.Velocity;
		var flat = Flat( velocity );
		float speed = flat.Length;
		var wish = WishDirection();

		if ( wish.Length > 0.1f )
		{
			var target = wish * MathF.Max( speed, S( StandSpeed ) );
			flat = Vector3.Lerp( flat, target, DoubleJumpRedirect );
			if ( flat.Length < speed && flat.Length > 0.1f ) flat = flat.Normal * speed;
		}

		body.Velocity = new Vector3( flat.x, flat.y, MathF.Max( velocity.z, JumpSpeedFor( DoubleJumpHeight ) ) );
		CanDoubleJump = false;
		_sinceJumpPressed = 99f;
		_sinceJump = 0f;
		DoubleJumps++;
		_fovPulse = DoubleJumpFovPulse;
	}

	/// <summary>
	/// Lurch: shortly after a jump, a new movement key bends your momentum toward it, at a cost in speed.
	/// Later in the air the same press gives a weaker turn.
	/// </summary>
	void Lurch()
	{
		var wish = WishDirection();
		if ( wish.Length < 0.1f ) return;

		var body = Controller.Body;
		var flat = Flat( body.Velocity );
		float speed = flat.Length;
		if ( speed < 1f ) return;

		var direction = flat / speed;
		float angle = Vector3.GetAngle( direction, wish );
		if ( angle < 1f ) return;

		bool lurch = _sinceJump <= LurchWindow;
		if ( !lurch && angle > 120f ) return;

		float fade = 1f - Clamp01( _sinceJump / LurchWindow );
		float turn = lurch ? angle * LurchStrength * fade : angle * TapStrafeStrength;

		// Turn toward the input. A straight reversal has no shorter way round, so blend through the side.
		float amount = Clamp01( turn / angle );
		var turned = Vector3.Lerp( direction, wish, amount );
		if ( turned.Length < 0.01f ) turned = Vector3.Cross( Vector3.Up, direction );
		turned = turned.Normal;

		float kept = speed * ( 1f - LurchSpeedLoss * ( turn / 180f ) );
		body.Velocity = new Vector3( turned.x * kept, turned.y * kept, body.Velocity.z );
	}

	/// <summary>
	/// Looks for a wall to run on beside, diagonally ahead of, or in front of the player.
	/// </summary>
	bool TryCatchWall()
	{
		if ( !_optWallRun ) return false;
		if ( _sinceWall < WallReattachDelay ) return false;
		if ( Controller.IsDucking ) return false;

		var wish = WishDirection();
		if ( wish.Length < 0.1f ) return false;

		var body = Controller.Body;
		var feet = Controller.WorldPosition;
		var centre = feet + Vector3.Up * ( Controller.BodyHeight * 0.5f );

		// Need some air under us, so we don't wall run off the floor.
		var floor = Probe( centre, centre + Vector3.Down * ( Controller.BodyHeight * 0.5f + WallrunMinHeight ) );
		if ( floor.Hit ) return false;

		var flat = Flat( body.Velocity );
		float speed = flat.Length;
		var moving = speed > 30f ? flat.Normal : wish;
		var right = Vector3.Cross( moving, Vector3.Up ).Normal;
		float reach = Controller.BodyRadius + WallrunReach;

		bool found = false;
		float bestDistance = 99999f;
		var bestNormal = Vector3.Zero;
		var bestPoint = Vector3.Zero;
		for ( int i = 0; i < 5; i++ )
		{
			var direction = i == 0 ? right : i == 1 ? -right : i == 2 ? ( moving + right ).Normal : i == 3 ? ( moving - right ).Normal : moving;
			var hit = Probe( centre, centre + direction * reach );
			if ( !hit.Hit || hit.StartedSolid ) continue;
			if ( MathF.Abs( hit.Normal.z ) > 0.3f ) continue;
			if ( hit.Distance < bestDistance )
			{
				bestDistance = hit.Distance;
				bestNormal = hit.Normal;
				bestPoint = hit.HitPosition;
				found = true;
			}
		}
		if ( !found ) return false;

		var normal = Flat( bestNormal ).Normal;

		// Pulling away from the wall? No wall run.
		if ( Vector3.Dot( wish, normal ) > 0.5f ) return false;

		// The wall you last left is off limits until you touch the ground or another wall.
		if ( _lastWallLocked && Vector3.Dot( normal, _lastWallNormal ) > 0.9f
			&& MathF.Abs( Vector3.Dot( bestPoint - _lastWallPoint, normal ) ) < 16f )
			return false;

		// Run the way you are looking if that is along the wall, else the way you are moving.
		var look = Flat( Controller.EyeAngles.ToRotation().Forward ).Normal;
		var tangent = Vector3.Cross( normal, Vector3.Up ).Normal;
		float lookAlong = Vector3.Dot( look, tangent );
		var reference = MathF.Abs( lookAlong ) > 0.25f ? look : moving;
		if ( Vector3.Dot( tangent, reference ) < 0f ) tangent = -tangent;

		// Running nearly straight into a wall is a mantle or a bonk, not a wall run.
		float along = Vector3.Dot( flat, tangent );
		if ( MathF.Abs( lookAlong ) < 0.25f && along < S( WallrunMinStartSpeed ) ) return false;

		// Hitting the wall at an angle turns most of your speed along it.
		along = MathF.Max( along, speed * 0.75f );
		if ( along < S( WallrunMinStartSpeed ) * 0.5f ) return false;

		_wallNormal = normal;
		_wallTangent = tangent;

		// Catch the player: kill the fall and give a little lift.
		float vertical = body.Velocity.z;
		vertical = vertical < 0f ? S( WallrunStartLift ) : MathF.Min( vertical + S( WallrunStartLift ) * 0.5f, S( WallrunMaxUpSpeed ) );
		body.Velocity = tangent * along + Vector3.Up * vertical;

		CanDoubleJump = true;
		_wallJumpCoyote = false;
		WallTime = 0f;
		WallSliding = false;
		_wallGap = 0f;
		_wallGapTarget = 0f;
		WallStarts++;
		WallNormal = normal;
		SetState( WallrunState.WallRun );
		return true;
	}

	/// <summary>
	/// Looks along the flight path for a wall we are about to run on, so the view can lean in before we touch.
	/// Returns 0 with nothing coming, rising to 1 at contact, and leaves the wall's normal in _comingNormal.
	/// </summary>
	float AnticipateWall()
	{
		if ( !_optWallRun || State != WallrunState.Air || !( Controller.Mode is WallrunMove ) ) return 0f;
		if ( _sinceWall < WallReattachDelay || Controller.IsDucking ) return 0f;

		// No lean unless the catch would happen: that needs a direction held.
		var wish = WishDirection();
		if ( wish.Length < 0.1f ) return 0f;

		var flat = Flat( IsProxy ? _proxyVelocity : Controller.Body.Velocity );
		float speed = flat.Length;
		if ( speed < S( WallrunMinStartSpeed ) * 0.5f ) return 0f;

		var feet = Controller.WorldPosition;
		var centre = feet + Vector3.Up * ( Controller.BodyHeight * 0.5f );
		var moving = flat.Normal;
		var right = Vector3.Cross( moving, Vector3.Up ).Normal;
		float radius = Controller.BodyRadius;
		float range = radius + speed * AnticipateTime;
		var look = Flat( Controller.EyeAngles.ToRotation().Forward ).Normal;

		float best = 0f;
		for ( int i = 0; i < 3; i++ )
		{
			// Straight along the path, and a little to each side to pick up walls we are closing on at a shallow angle.
			var direction = i == 0 ? moving : i == 1 ? ( moving + right * 0.5f ).Normal : ( moving - right * 0.5f ).Normal;
			var hit = Probe( centre, centre + direction * range );
			if ( !hit.Hit || hit.StartedSolid ) continue;
			if ( MathF.Abs( hit.Normal.z ) > 0.3f ) continue;

			var normal = Flat( hit.Normal ).Normal;
			if ( Vector3.Dot( wish, normal ) > 0.5f ) continue;

			// The same rules the catch uses: not the wall we just left, and not a wall we would only bonk into.
			if ( _lastWallLocked && Vector3.Dot( normal, _lastWallNormal ) > 0.9f
				&& MathF.Abs( Vector3.Dot( hit.HitPosition - _lastWallPoint, normal ) ) < 16f )
				continue;

			var tangent = Vector3.Cross( normal, Vector3.Up ).Normal;
			float lookAlong = MathF.Abs( Vector3.Dot( look, tangent ) );
			float along = MathF.Abs( Vector3.Dot( flat, tangent ) );
			if ( lookAlong < 0.25f && along < S( WallrunMinStartSpeed ) ) continue;

			// Time until the body's edge reaches the wall at the speed we are closing on it.
			float closing = -Vector3.Dot( flat, normal );
			if ( closing < 1f ) continue;
			float gap = Vector3.Dot( centre - hit.HitPosition, normal ) - radius - WallrunReach;
			float time = MathF.Max( gap, 0f ) / closing;
			float near = Clamp01( 1f - time / AnticipateTime );
			if ( near > best )
			{
				best = near;
				_comingNormal = normal;
			}
		}

		// Ease in, so the lean starts gently and is nearly full at contact.
		return best * best * ( 3f - 2f * best );
	}

	void LeaveWall( bool pushOff )
	{
		WallSliding = false;
		_wallJumpCoyote = true;
		CanDoubleJump = true;
		_lastWallNormal = _wallNormal;
		_lastWallPoint = Controller.WorldPosition + Vector3.Up * ( Controller.BodyHeight * 0.5f ) - _wallNormal * Controller.BodyRadius;
		_lastWallLocked = _optSameWall;
		_sinceWall = 0f;
		Controller.Body.GravityScale = _gravityScale;

		if ( pushOff )
		{
			Controller.Body.Velocity = Controller.Body.Velocity + _wallNormal * S( 60f );
		}

		SetState( WallrunState.Air );
	}

	/// <summary>
	/// Running along a wall. No gravity at first, then it creeps back in. Out of time, you cling and slide down.
	/// </summary>
	void RunOnWall( float delta )
	{
		var body = Controller.Body;
		var centre = Controller.WorldPosition + Vector3.Up * ( Controller.BodyHeight * 0.5f );
		var hit = Probe( centre, centre - _wallNormal * ( Controller.BodyRadius + WallrunReach + 4f + _wallGap ) );

		if ( !_optWallRun || !hit.Hit || hit.StartedSolid || MathF.Abs( hit.Normal.z ) > 0.3f )
		{
			LeaveWall( false );
			base.AddVelocity();
			return;
		}

		var normal = Flat( hit.Normal ).Normal;

		// Running round a gentle curve carries the view round with it.
		float bend = SignedYaw( _wallNormal, normal );
		if ( MathF.Abs( bend ) > 0.001f && MathF.Abs( bend ) < WallrunTurnMaxStep ) _turnPending += bend;

		_wallNormal = normal;
		WallNormal = normal;
		var tangent = Vector3.Cross( normal, Vector3.Up ).Normal;
		if ( Vector3.Dot( tangent, _wallTangent ) < 0f ) tangent = -tangent;
		_wallTangent = tangent;

		if ( WantsJump() )
		{
			WallJump();
			return;
		}

		var wish = WishDirection();

		// Crouch to drop off, or steer hard away from the wall. Touching the floor ends it too.
		if ( Controller.IsDucking || Vector3.Dot( wish, normal ) > 0.7f )
		{
			LeaveWall( true );
			return;
		}
		if ( Controller.IsOnGround )
		{
			LeaveWall( false );
			return;
		}

		WallTime += delta;

		// Looking at the wall and pushing into it near its top: climb over it.
		var look = Flat( Controller.EyeAngles.ToRotation().Forward ).Normal;
		if ( Vector3.Dot( look, -normal ) > 0.3f && TryMantle() ) return;

		body.GravityScale = 0f;

		var velocity = body.Velocity;
		float along = Vector3.Dot( velocity, tangent );

		// Where the wall surface is along its normal. Remembered while flush against it, so that
		// a pillar's face beside us is not mistaken for the wall itself.
		float touch = Vector3.Dot( normal, hit.HitPosition );
		float middle = Vector3.Dot( normal, centre );
		if ( _wallGap <= 0.01f && _wallGapTarget <= 0.01f ) _wallBase = touch;

		// Small things sticking out of the wall: ease out past them.
		UpdateWallBump( centre - normal * ( middle - _wallBase ), normal, tangent, along, delta );

		// Never let the gap fall behind where the body actually is, or the wall would be out of reach.
		_wallGap = MathF.Max( _wallGap, MathF.Min( WallrunBumpDepth + 4f, middle - Controller.BodyRadius - _wallBase - 2f ) );

		// A wall ahead facing back at us: carry the run round onto it.
		if ( _wallGapTarget <= 0.01f && _wallGap < 1f && TryCornerTransfer( centre, normal, tangent, along, delta ) )
		{
			normal = _wallNormal;
			tangent = _wallTangent;
			velocity = body.Velocity;
		}

		float push = Vector3.Dot( wish, tangent );

		// Out of time, or too slow to run: keep clinging, but slide down the wall.
		float maxTime = WallrunMaxTime * _optWallTime;
		WallSliding = WallTime > maxTime || ( MathF.Abs( along ) < 40f && WallTime > 0.3f );

		float top = S( WallrunSpeed );
		if ( WallSliding )
		{
			along = Drag( tangent * along, WallSlideFriction, delta ).Length * MathF.Sign( along );
		}
		else if ( along > top )
		{
			along -= ( along - top ) * WallrunOverspeedDecay * delta;
		}
		else if ( push > 0.1f )
		{
			along = MathF.Min( along + S( WallrunAccel ) * push * delta, top );
		}
		else
		{
			along = Drag( tangent * along, 1f, delta ).Length * MathF.Sign( along );
		}

		float vertical = velocity.z;
		if ( WallSliding )
		{
			vertical = Approach( vertical, -S( WallSlideSpeed ), Gravity() * 0.6f * delta );
		}
		else
		{
			if ( WallTime < WallrunNoGravityTime )
			{
				vertical = Approach( vertical, 0f, S( 500f ) * delta );
			}
			else
			{
				float fraction = Clamp01( ( WallTime - WallrunNoGravityTime ) / MathF.Max( maxTime - WallrunNoGravityTime, 0.01f ) );
				float scale = WallrunGravityStart + ( WallrunGravityEnd - WallrunGravityStart ) * fraction;
				vertical -= Gravity() * scale * delta;
			}
			vertical = MathF.Max( -S( WallrunMaxFallSpeed ), MathF.Min( S( WallrunMaxUpSpeed ), vertical ) );
		}

		// Hug the wall, or stand off it by the bump gap while passing something sticking out.
		// Beside a pillar its face is nearer than the wall, so never aim closer than that.
		float wanted = MathF.Max( touch, _wallBase + _wallGap ) + Controller.BodyRadius;
		float away = ( wanted - middle ) * 20f;
		if ( _wallGap <= 0.01f ) away -= WallrunStick;
		away = MathF.Max( -S( WallrunBumpSpeed ), MathF.Min( S( WallrunBumpSpeed ), away ) );

		body.Velocity = tangent * along + Vector3.Up * vertical + normal * away;
		Speed = MathF.Abs( along );
		_wallDistance = middle - touch;
	}

	/// <summary>
	/// The turn from one flat direction to another, in degrees, positive to the left.
	/// </summary>
	float SignedYaw( Vector3 from, Vector3 to )
	{
		float angle = Vector3.GetAngle( Flat( from ), Flat( to ) );
		return Vector3.Cross( Flat( from ), Flat( to ) ).z < 0f ? -angle : angle;
	}

	/// <summary>
	/// Something small sticking out of the wall ahead, such as a pillar, trim or frame: find how far out
	/// from the wall clears it and ease out to that, so the run carries on past it. Ease back in once it
	/// is behind. Anything deeper is a real wall, left to the corner transfer.
	/// </summary>
	void UpdateWallBump( Vector3 wallPoint, Vector3 normal, Vector3 tangent, float along, float delta )
	{
		_wallGapTarget = 0f;
		if ( along >= 40f && !WallSliding )
		{
			float lookahead = MathF.Max( 32f, along * WallrunBumpLookTime ) + Controller.BodyRadius;
			for ( int step = 0; step <= 6; step++ )
			{
				float offset = step * 4f;
				if ( offset > WallrunBumpDepth + 0.01f ) break;

				// Look along the line the near side of the body would take at this distance from the wall,
				// with a little extra so it does not catch the bump's edge going past.
				float margin = offset > 0f ? 2f : 0f;
				var from = wallPoint + normal * ( offset + margin + 0.5f ) - tangent * Controller.BodyRadius;
				var ahead = Probe( from, from + tangent * ( lookahead + Controller.BodyRadius ) );
				if ( ahead.StartedSolid ) continue;

				bool facing = ahead.Hit && MathF.Abs( ahead.Normal.z ) < 0.3f && Vector3.Dot( Flat( ahead.Normal ).Normal, tangent ) < -0.5f;
				if ( facing ) continue;

				_wallGapTarget = offset + margin;
				break;
			}
		}

		_wallGap = Approach( _wallGap, _wallGapTarget, WallrunBumpSpeed * delta );
	}

	/// <summary>
	/// Running into an inner corner: if a wall ahead faces back at us, switch the run onto it,
	/// keeping speed, and turn the view with it.
	/// </summary>
	bool TryCornerTransfer( Vector3 centre, Vector3 normal, Vector3 tangent, float along, float delta )
	{
		if ( WallSliding || along < S( WallrunMinStartSpeed ) ) return false;

		var ahead = Probe( centre, centre + tangent * ( Controller.BodyRadius + WallrunCornerLookahead + along * delta ) );
		if ( !ahead.Hit || ahead.StartedSolid || MathF.Abs( ahead.Normal.z ) > 0.3f ) return false;

		var newNormal = Flat( ahead.Normal ).Normal;

		// It must face back along the run, a real inner corner, and not be the same wall again.
		if ( Vector3.Dot( newNormal, tangent ) > -0.5f || Vector3.Dot( newNormal, normal ) > 0.9f ) return false;

		// Run away from the old wall along the new one.
		var newTangent = Vector3.Cross( newNormal, Vector3.Up ).Normal;
		if ( Vector3.Dot( newTangent, normal ) < 0f ) newTangent = -newTangent;

		_turnPending += SignedYaw( normal, newNormal );

		var body = Controller.Body;
		body.Velocity = newTangent * along + Vector3.Up * body.Velocity.z;
		_wallNormal = newNormal;
		_wallTangent = newTangent;
		return true;
	}

	/// <summary>
	/// Kick off the wall: keep your speed along it, push out, and turn toward where you are steering.
	/// </summary>
	void WallJump()
	{
		var body = Controller.Body;
		var normal = _wallNormal;
		var flat = Flat( body.Velocity );
		flat -= normal * Vector3.Dot( flat, normal );
		flat += normal * S( WallJumpPushOff );

		var wish = WishDirection();
		if ( wish.Length > 0.1f && Vector3.Dot( wish, normal ) > -0.3f )
		{
			float speed = flat.Length;
			flat = Vector3.Lerp( flat, wish * speed, WallJumpRedirect );
			if ( flat.Length > 0.1f ) flat = flat.Normal * speed;
		}

		float vertical = MathF.Max( body.Velocity.z, 0f ) * 0.25f + JumpSpeedFor( WallJumpHeight );

		if ( State == WallrunState.WallRun ) LeaveWall( false );
		body.Velocity = new Vector3( flat.x, flat.y, vertical );

		_wallJumpCoyote = false;
		CanDoubleJump = true;
		_sinceJumpPressed = 99f;
		_sinceJump = 0f;
		WallJumps++;
		WallNormal = normal;

		var right = Controller.EyeAngles.ToRotation().Right;
		_rollKick = WallJumpRollKick * Vector3.Dot( normal, right );
		_fovPulse = DoubleJumpFovPulse * 0.6f;
	}

	/// <summary>
	/// Looks for a ledge ahead that can be climbed onto.
	/// </summary>
	bool TryMantle()
	{
		if ( !_optMantle ) return false;

		var body = Controller.Body;
		if ( body.Velocity.z > S( 300f ) ) return false;

		var wish = WishDirection();
		var look = Flat( Controller.EyeAngles.ToRotation().Forward ).Normal;

		// Need to be pushing toward the ledge, and looking roughly at it.
		if ( wish.Length < 0.1f || Vector3.Dot( wish, look ) < 0.3f ) return false;

		var feet = Controller.WorldPosition;
		float radius = Controller.BodyRadius;

		// Something in front of us at chest height?
		var chest = feet + Vector3.Up * ( Controller.BodyHeight * 0.6f );
		var wall = Probe( chest, chest + wish * ( radius + MantleReach ) );
		if ( !wall.Hit || wall.StartedSolid || MathF.Abs( wall.Normal.z ) > 0.7f ) return false;

		var into = -Flat( wall.Normal ).Normal;
		if ( Vector3.Dot( wish, into ) < 0.5f ) return false;

		// The ledge top, just past the wall face.
		var over = wall.HitPosition + into * ( radius + 2f );
		var above = new Vector3( over.x, over.y, feet.z + MantleMaxHeight );
		var top = Probe( above, new Vector3( over.x, over.y, feet.z + MantleMinHeight ) );
		if ( !top.Hit || top.StartedSolid || top.Normal.z < 0.7f ) return false;

		float rise = top.HitPosition.z - feet.z;
		if ( rise < MantleMinHeight || rise > MantleMaxHeight ) return false;

		// Room to stand on it.
		var standing = top.HitPosition + Vector3.Up * 4f;
		var room = Probe( standing, standing + Vector3.Up * Controller.BodyHeight );
		if ( room.Hit ) return false;

		BeginMantle( top.HitPosition.z, into, rise );
		return true;
	}

	/// <summary>
	/// Starts a climb onto a ledge, from the air, a wall run or a hang.
	/// </summary>
	void BeginMantle( float ledgeHeight, Vector3 into, float rise )
	{
		var body = Controller.Body;

		// Leaving a wall run this way locks that wall like any other exit, without the wall-jump grace.
		if ( State == WallrunState.WallRun )
		{
			_lastWallNormal = _wallNormal;
			_lastWallPoint = Controller.WorldPosition + Vector3.Up * ( Controller.BodyHeight * 0.5f ) - _wallNormal * Controller.BodyRadius;
			_lastWallLocked = _optSameWall;
			_sinceWall = 0f;
			WallSliding = false;
		}

		// Taller ledges take a little longer. Speed you had toward the ledge carries over it.
		float duration = MantleTime * ( 0.7f + 0.45f * Clamp01( rise / MantleMaxHeight ) );
		_mantleTarget = ledgeHeight + 3f;
		_mantleDirection = into;
		_mantleClimbSpeed = MathF.Max( 120f, rise / ( duration * 0.65f ) );
		_mantleExit = MathF.Max( S( MantleExitSpeed ), Vector3.Dot( Flat( body.Velocity ), into ) * 0.6f );
		_mantleTime = 0f;
		CanDoubleJump = true;
		Mantles++;
		SetState( WallrunState.Mantle );
	}

	/// <summary>
	/// Coming down at a ledge about head height, facing it but not pushing toward it (that mantles):
	/// catch it by the hands and hang there.
	/// </summary>
	bool TryHang()
	{
		if ( !_optMantle ) return false;

		var body = Controller.Body;
		if ( _sinceHang < 0.5f || body.Velocity.z > S( 60f ) ) return false;

		var look = Flat( Controller.EyeAngles.ToRotation().Forward ).Normal;
		var wish = WishDirection();
		if ( wish.Length > 0.1f && Vector3.Dot( wish, look ) > 0.3f ) return false;

		var feet = Controller.WorldPosition;
		float radius = Controller.BodyRadius;
		var chest = feet + Vector3.Up * ( Controller.BodyHeight * 0.6f );
		var wall = Probe( chest, chest + look * ( radius + MantleReach + 6f ) );
		if ( !wall.Hit || wall.StartedSolid || MathF.Abs( wall.Normal.z ) > 0.7f ) return false;

		var into = -Flat( wall.Normal ).Normal;
		if ( Vector3.Dot( look, into ) < 0.6f ) return false;

		// A ledge top within reach of the hands: about eye height.
		var over = wall.HitPosition + into * ( radius + 2f );
		float eye = feet.z + HangEyeHeight;
		var top = Probe( new Vector3( over.x, over.y, eye + 18f ), new Vector3( over.x, over.y, eye - 20f ) );
		if ( !top.Hit || top.StartedSolid || top.Normal.z < 0.7f ) return false;

		// Hang with the eyes just over the top, flat against the wall.
		float ledge = top.HitPosition.z;
		var against = wall.HitPosition - into * ( radius + 0.5f );
		_hangPoint = new Vector3( against.x, against.y, ledge - HangEyeHeight + 3f );
		_hangDirection = into;
		_hangLedge = ledge;

		body.Velocity = Vector3.Zero;
		CanDoubleJump = true;
		WallSliding = false;
		Hangs++;
		SetState( WallrunState.Hang );
		return true;
	}

	/// <summary>
	/// Hanging off a ledge by the hands: forward climbs over, jump kicks off backwards, crouch lets go.
	/// </summary>
	void HangOn( float delta, bool crouchPressed )
	{
		var body = Controller.Body;
		body.GravityScale = 0f;

		// Hold position against the wall under the ledge.
		var pull = ( _hangPoint - Controller.WorldPosition ) * 15f;
		if ( pull.Length > 400f ) pull = pull.Normal * 400f;
		body.Velocity = pull;

		if ( WantsJump() )
		{
			_sinceJumpPressed = 99f;
			_sinceJump = 0f;
			LetGoOfLedge( -_hangDirection * S( HangJumpBack ) + Vector3.Up * Controller.JumpSpeed );
			return;
		}

		var wish = WishDirection();
		float push = wish.Length > 0.1f ? Vector3.Dot( wish, _hangDirection ) : 0f;

		// Forward: climb over. A mantle from here.
		if ( push > 0.5f )
		{
			_sinceHang = 0f;
			BeginMantle( _hangLedge, _hangDirection, _hangLedge - Controller.WorldPosition.z );
			return;
		}

		// Crouch, or pulling away: drop.
		if ( crouchPressed || push < -0.5f ) LetGoOfLedge( -_hangDirection * S( 60f ) );
	}

	void LetGoOfLedge( Vector3 velocity )
	{
		_sinceHang = 0f;
		Controller.Body.GravityScale = _gravityScale;
		Controller.Body.Velocity = velocity;
		SetState( WallrunState.Air );
	}

	/// <summary>
	/// Climbing a ledge: up until your feet clear it, then forward onto it. Jump to pop off the top early.
	/// </summary>
	void Climb( float delta )
	{
		var body = Controller.Body;
		_mantleTime += delta;
		body.GravityScale = 0f;

		if ( WantsJump() && _mantleTime > MantleTime * 0.2f )
		{
			body.GravityScale = _gravityScale;
			body.Velocity = _mantleDirection * _mantleExit + Vector3.Up * JumpSpeedFor( JumpHeight );
			_sinceJumpPressed = 99f;
			_sinceJump = 0f;
			SetState( WallrunState.Air );
			return;
		}

		if ( Controller.WorldPosition.z < _mantleTarget && _mantleTime < 1.2f )
		{
			body.Velocity = Vector3.Up * _mantleClimbSpeed + _mantleDirection * 20f;
			return;
		}

		body.GravityScale = _gravityScale;
		body.Velocity = _mantleDirection * _mantleExit;
		CanDoubleJump = true;
		SetState( WallrunState.Air );
	}

	/// <summary>
	/// Another player's wall run is not sent over the network, only where they are. So it is read from
	/// how they move: in the air, travelling along a wall within reach, and neither rising nor falling
	/// faster than a wall run allows. It fills in the same state the body pose uses for your own player.
	/// </summary>
	void WatchProxy( float delta )
	{
		var feet = Controller.WorldPosition;
		if ( _proxyLastKnown && delta > 0.0001f )
		{
			var moved = ( feet - _proxyLast ) / delta;

			// A respawn or teleport is not movement.
			if ( moved.Length > 4000f ) moved = Vector3.Zero;
			_proxyVelocity = Vector3.Lerp( _proxyVelocity, moved, Clamp01( delta * 15f ) );
		}
		_proxyLast = feet;
		_proxyLastKnown = true;
		_sinceWall += delta;

		var centre = feet + Vector3.Up * ( Controller.BodyHeight * 0.5f );
		var flat = Flat( _proxyVelocity );
		float speed = flat.Length;
		float vertical = _proxyVelocity.z;
		bool wasOnWall = State == WallrunState.WallRun;
		bool grounded = Controller.IsOnGround;

		bool found = false;
		var normal = Vector3.Zero;
		float distance = 0f;

		bool airborne = _optWallRun && !grounded && !Controller.IsDucking
			&& !Probe( centre, centre + Vector3.Down * ( Controller.BodyHeight * 0.5f + WallrunMinHeight ) ).Hit;
		bool wallPace = vertical < S( WallrunMaxUpSpeed ) + 60f && vertical > -S( WallSlideSpeed ) - 60f;

		if ( airborne && wallPace && wasOnWall )
		{
			// Still there, and not kicking off it.
			var hit = Probe( centre, centre - _wallNormal * ( Controller.BodyRadius + WallrunReach + 4f + WallrunBumpDepth ) );
			if ( hit.Hit && !hit.StartedSolid && MathF.Abs( hit.Normal.z ) <= 0.3f && Vector3.Dot( flat, _wallNormal ) < S( 100f ) )
			{
				found = true;
				normal = Flat( hit.Normal ).Normal;
				distance = hit.Distance;
			}
		}
		else if ( airborne && wallPace && _sinceWall >= WallReattachDelay && speed >= S( WallrunMinStartSpeed ) * 0.5f )
		{
			var moving = flat.Normal;
			var right = Vector3.Cross( moving, Vector3.Up ).Normal;
			float best = Controller.BodyRadius + WallrunReach + 4f;
			for ( int i = 0; i < 2; i++ )
			{
				var hit = Probe( centre, centre + ( i == 0 ? right : -right ) * best );
				if ( !hit.Hit || hit.StartedSolid || MathF.Abs( hit.Normal.z ) > 0.3f ) continue;
				if ( hit.Distance >= best ) continue;

				var side = Flat( hit.Normal ).Normal;

				// Travelling along it, not into or away from it.
				if ( MathF.Abs( Vector3.Dot( moving, side ) ) > 0.5f ) continue;

				// The wall they last left is off limits until they touch the ground or another wall.
				if ( _lastWallLocked && Vector3.Dot( side, _lastWallNormal ) > 0.9f
					&& MathF.Abs( Vector3.Dot( hit.HitPosition - _lastWallPoint, side ) ) < 16f )
					continue;

				found = true;
				normal = side;
				distance = hit.Distance;
				best = hit.Distance;
			}
		}

		if ( found )
		{
			var tangent = Vector3.Cross( normal, Vector3.Up ).Normal;
			if ( Vector3.Dot( tangent, speed > 5f ? flat : _wallTangent ) < 0f ) tangent = -tangent;

			_wallNormal = normal;
			_wallTangent = tangent;
			_wallDistance = distance;
			WallNormal = normal;
			Speed = MathF.Abs( Vector3.Dot( flat, tangent ) );
			WallSliding = Speed < 40f || vertical < -S( WallrunMaxFallSpeed ) - 10f;
			SetState( WallrunState.WallRun );
		}
		else
		{
			if ( wasOnWall )
			{
				_lastWallNormal = _wallNormal;
				_lastWallPoint = centre - _wallNormal * Controller.BodyRadius;
				_lastWallLocked = _optSameWall;
				_sinceWall = 0f;
			}
			if ( grounded ) _lastWallLocked = false;

			WallSliding = false;
			Speed = speed;
			SetState( grounded ? WallrunState.Ground : WallrunState.Air );
		}

		Anticipation = AnticipateWall();
	}

	/// <summary>
	/// On a wall the body faces along it and tips over about the hips, head out and feet in, so the feet
	/// are planted on the wall instead of hanging beside it.
	/// </summary>
	protected override void OnRotateRenderBody( SkinnedModelRenderer renderer )
	{
		if ( IsProxy ) WatchProxy( Time.Delta );

		bool onWall = State == WallrunState.WallRun;

		// The lean goes on top of the upright facing each frame. Take it off before working the facing out.
		if ( _bodyFacingKnown ) renderer.WorldRotation = _bodyFacing;

		if ( onWall )
		{
			var along = Rotation.LookAt( _wallTangent, Vector3.Up );
			renderer.WorldRotation = Rotation.Slerp( renderer.WorldRotation, along, Clamp01( Time.Delta * WallrunBodyTurnRate ) );
		}
		else
		{
			base.OnRotateRenderBody( renderer );
		}

		_bodyFacing = renderer.WorldRotation;
		_bodyFacingKnown = true;

		// The lean is kept as a direction and an amount in one, so it can swing from one wall to the
		// next through upright. With a wall run coming it starts early, as the view does.
		var wanted = Vector3.Zero;
		if ( onWall ) wanted = _wallNormal;
		else if ( Anticipation > 0f ) wanted = _comingNormal * ( Anticipation * AnticipateBody );

		var change = wanted - _bodyLean;
		float step = Time.Delta * BodyLeanRate;
		_bodyLean = change.Length <= step ? wanted : _bodyLean + change.Normal * step;

		float amount = MathF.Min( _bodyLean.Length, 1f );
		if ( amount <= 0.001f )
		{
			_bodySlide = 0f;
			return;
		}

		float angle = WallrunBodyLean * amount;
		var normal = _bodyLean.Normal;
		var axis = Vector3.Cross( Vector3.Up, normal ).Normal;
		var tilt = Rotation.FromAxis( axis, angle );
		if ( Vector3.Dot( tilt * Vector3.Up, normal ) < 0f ) tilt = Rotation.FromAxis( axis, -angle );

		renderer.WorldRotation = tilt * _bodyFacing;

		// Turn about the hips, not the feet: the feet swing in to the wall and the head swings out.
		var hips = ( Vector3.Up - tilt * Vector3.Up ) * WallrunBodyPivot;

		// Then, once on the wall, slide the whole body in or out so the soles sit on it.
		float slide = 0f;
		if ( onWall )
		{
			float swing = WallrunBodyPivot * MathF.Sin( angle * MathF.PI / 180f );
			slide = WallrunFootGap - ( _wallDistance - swing );
			slide = MathF.Max( -12f, MathF.Min( 12f, slide ) );
		}
		_bodySlide = Approach( _bodySlide, slide, Time.Delta * BodySlideRate );

		renderer.WorldPosition = renderer.WorldPosition + hips + normal * _bodySlide;
	}

	/// <summary>
	/// Running on a wall is running: drive the legs from the speed along it.
	/// </summary>
	protected override void OnUpdateAnimatorVelocity( SkinnedModelRenderer renderer )
	{
		base.OnUpdateAnimatorVelocity( renderer );
		if ( State != WallrunState.WallRun ) return;

		float pace = WallSliding ? 0f : Speed;
		BodyNumber( renderer, "move_groundspeed", pace );
		BodyNumber( renderer, "move_x", pace );
		BodyNumber( renderer, "move_y", 0f );
		BodyNumber( renderer, "move_z", 0f );
		BodyNumber( renderer, "wish_groundspeed", pace );
		BodyNumber( renderer, "wish_x", pace );
		BodyNumber( renderer, "wish_y", 0f );
		BodyNumber( renderer, "wish_z", 0f );
	}

	/// <summary>
	/// The wall counts as ground for the body, so it runs instead of holding the falling pose.
	/// Clinging and sliding down keeps the falling pose.
	/// </summary>
	protected override void OnUpdateAnimatorState( SkinnedModelRenderer renderer )
	{
		base.OnUpdateAnimatorState( renderer );
		if ( State == WallrunState.WallRun && !WallSliding ) BodyFlag( renderer, "b_grounded", true );
	}

	// The engine's own parameter setters cannot be called from a script, so these do the same job.
	void BodyNumber( SkinnedModelRenderer renderer, string name, float value )
	{
		if ( renderer.Animation.Graph is not null ) renderer.Animation.Parameters.TrySet( name, value );
		else renderer.Set( name, value );
	}

	void BodyFlag( SkinnedModelRenderer renderer, string name, bool value )
	{
		if ( renderer.Animation.Graph is not null ) renderer.Animation.Parameters.TrySet( name, value );
		else renderer.Set( name, value );
	}

	/// <summary>
	/// The game's camera hook: wall and slide tilt, the landing dip, and a field of view that opens up with speed.
	/// </summary>
	public void OnCameraPostSetup( CameraComponent camera )
	{
		CameraCalls++;
		if ( IsProxy || !( Controller.Mode is WallrunMove ) ) return;

		float roll = _roll + _rollKick;
		if ( MathF.Abs( roll ) > 0.01f )
		{
			camera.WorldRotation = camera.WorldRotation * Rotation.FromRoll( roll );
		}
		if ( _landDip > 0.01f )
		{
			camera.WorldPosition = camera.WorldPosition + Vector3.Down * _landDip;
		}
		float fov = _fovAdd + _fovPulse;
		if ( MathF.Abs( fov ) > 0.01f )
		{
			camera.FieldOfView = camera.FieldOfView + fov;
		}
	}

	/// <summary>
	/// Runs after the game has placed the gun for this frame, so slides and wall runs can cant it.
	/// </summary>
	protected override void OnPreRender()
	{
		if ( IsProxy || !( Controller.Mode is WallrunMove ) ) return;
		if ( _slideBlend <= 0.001f && _wallBlend <= 0.001f ) return;

		var right = Controller.EyeAngles.ToRotation().Right;
		float wallSide = Vector3.Dot( _leanNormal, right ) > 0f ? 1f : -1f;
		float gunRoll = -SlideGunRoll * _slideBlend + WallrunGunRoll * wallSide * _wallBlend;

		foreach ( var model in GameObject.GetComponentsInChildren<ViewModel>() )
		{
			var gun = model.GameObject;
			var rotation = gun.WorldRotation;

			// In a slide the gun also comes back, across and down a little; on a wall it just drops slightly.
			var offset = rotation.Forward * ( -1f * _slideBlend ) + rotation.Left * ( 2.5f * _slideBlend )
				+ rotation.Up * ( -1.75f * _slideBlend - 0.75f * _wallBlend );
			gun.WorldPosition = gun.WorldPosition + offset;
			gun.WorldRotation = rotation * Rotation.FromRoll( gunRoll );
		}
	}

	protected override void OnUpdate()
	{
		if ( IsProxy ) return;

		float delta = Time.Delta;
		bool onWall = State == WallrunState.WallRun;
		bool sliding = State == WallrunState.Slide;

		// Tilt away from the wall, and lean a little in a slide.
		float tilt = 0f;
		Anticipation = 0f;
		if ( !onWall )
		{
			Anticipation = AnticipateWall();
		}
		if ( onWall )
		{
			var right = Controller.EyeAngles.ToRotation().Right;
			_leanNormal = _wallNormal;
			tilt = WallrunTilt * ( Vector3.Dot( _wallNormal, right ) > 0f ? 1f : -1f );
		}
		else if ( Anticipation > 0f )
		{
			// A wall run is coming: start the lean now, so touching the wall does not snap the view over.
			var right = Controller.EyeAngles.ToRotation().Right;
			_leanNormal = _comingNormal;
			tilt = WallrunTilt * AnticipateTilt * Anticipation * ( Vector3.Dot( _comingNormal, right ) > 0f ? 1f : -1f );
		}
		else if ( sliding )
		{
			tilt = SlideTilt;
		}
		float ease = 1f - MathF.Exp( -TiltLerpRate * delta );
		_roll += ( tilt - _roll ) * ease;

		// Swing the view round with a curved wall or a corner, a part of the turn each frame.
		if ( MathF.Abs( _turnPending ) > 0.01f )
		{
			float turn = _turnPending * ( 1f - MathF.Exp( -WallrunTurnRate * delta ) );
			var angles = Controller.EyeAngles;
			Controller.EyeAngles = new Angles( angles.pitch, angles.yaw + turn, angles.roll );
			_turnPending -= turn;
		}
		if ( !onWall && MathF.Abs( _turnPending ) < 1f ) _turnPending = 0f;

		_slideBlend = Approach( _slideBlend, sliding ? 1f : 0f, delta * 6f );
		_wallBlend = Approach( _wallBlend, onWall ? 1f : Anticipation * AnticipateGun, delta * 6f );

		// Field of view: a little for sprinting and sliding, more as speed builds.
		float target = 0f;
		float pace = Speed / SpeedScale;
		if ( State == WallrunState.Ground && pace > StandSpeed * 1.15f ) target += SprintFovAdd;
		if ( sliding ) target += SlideFovAdd;
		target += SpeedFovAdd * Clamp01( ( pace - SpeedFovMinSpeed ) / ( SpeedFovMaxSpeed - SpeedFovMinSpeed ) );
		_fovAdd += ( target - _fovAdd ) * ( 1f - MathF.Exp( -FovLerpRate * delta ) );

		// Kicks and dips spring back.
		float recover = MathF.Exp( -LandRecover * delta );
		_landDip *= recover;
		_rollKick *= recover;
		_fovPulse *= recover;
	}
}
