/// <summary>
/// The sounds and effects for wallrun movement: jump kit puffs, slide sparks and scrape, landing dust,
/// and rushing air at speed. It watches the movement mode on the same player and reacts
/// to what it does. Everything here is made in code; there are no particle assets.
/// </summary>
[Title( "Wallrun Effects" )]
class WallrunFx : Component
{
	/// <summary>
	/// How loud the movement sounds are.
	/// </summary>
	[Property, Range( 0f, 1f )] public float Volume { get; set; } = 0.7f;

	/// <summary>
	/// Sparks, puffs and dust.
	/// </summary>
	[Property] public bool Particles { get; set; } = true;

	// Sparks
	const float SparkMinSpeed = 160f;
	const float SparkFullSpeed = 600f;
	const float SparkRateSlow = 50f;
	const float SparkRateFast = 220f;
	const int SparkStartBurst = 24;
	const float SparkLifetime = 0.45f;
	const float SparkBrightness = 3.5f;
	const float FeetForward = 42f;

	// Jump kit puffs
	const float JetLifetime = 0.28f;
	const float JetBrightness = 2.2f;

	// Sound
	const float SlideLoopLength = 1.6f;
	const float SlideLoopOverlap = 0.2f;
	const float WindLoopLength = 2.4f;
	const float WindLoopOverlap = 0.35f;
	const float WindMinSpeed = 300f;
	const float WindFullSpeed = 650f;

	ParticleEffect _sparks;
	ParticleEffect _jets;
	PointLight _glow;
	float _sparkCount;

	SoundHandle _slideA;
	SoundHandle _slideB;
	float _slideWait;
	SoundHandle _windA;
	SoundHandle _windB;
	float _windWait;

	bool _seen;
	int _jumps;
	int _doubleJumps;
	int _wallJumps;
	int _lands;
	int _hardLands;
	int _slideStarts;
	int _wallStarts;
	int _mantles;
	int _hangs;

	protected override void OnStart()
	{
		if ( IsProxy ) return;

		var sparkObject = new GameObject( true, "wallrun sparks" );
		sparkObject.Parent = GameObject;
		_sparks = sparkObject.AddComponent<ParticleEffect>();
		_sparks.MaxParticles = 400;
		_sparks.LocalSpace = 0f;
		_sparks.Lifetime = SparkLifetime;
		_sparks.Damping = 0.6f;
		_sparks.Force = true;
		_sparks.ForceDirection = Vector3.Down;
		_sparks.ForceScale = 900f;
		_sparks.Collision = true;
		_sparks.CollisionRadius = 1f;
		_sparks.Bounce = 0.35f;
		_sparks.Friction = 0.4f;
		_sparks.DieOnCollisionChance = 0.15f;
		_sparks.ApplyShape = true;
		_sparks.Scale = 0.6f;
		_sparks.Stretch = 4f;
		_sparks.ApplyColor = false;
		_sparks.ApplyAlpha = false;
		Streaks( sparkObject );

		_glow = sparkObject.AddComponent<PointLight>();
		_glow.LightColor = new Color( 1f, 0.5f, 0.15f );
		_glow.Radius = 90f;
		_glow.Shadows = false;
		_glow.Enabled = false;

		var jetObject = new GameObject( true, "wallrun jets" );
		jetObject.Parent = GameObject;
		_jets = jetObject.AddComponent<ParticleEffect>();
		_jets.MaxParticles = 200;
		_jets.LocalSpace = 0f;
		_jets.Lifetime = JetLifetime;
		_jets.Damping = 3f;
		_jets.ApplyShape = true;
		_jets.Scale = 2.2f;
		_jets.Stretch = 3f;
		_jets.ApplyColor = false;
		_jets.ApplyAlpha = false;
		Streaks( jetObject );
	}

	/// <summary>
	/// Draws an effect's particles as glowing streaks along the way they are moving.
	/// </summary>
	void Streaks( GameObject target )
	{
		var renderer = target.AddComponent<ParticleSpriteRenderer>();
		renderer.Sprite = Sprite.FromTexture( Texture.White );
		renderer.Additive = true;
		renderer.Lighting = false;
		renderer.Shadows = false;
		renderer.Opaque = false;
		renderer.FaceVelocity = true;
		renderer.MotionBlur = true;
		renderer.LeadingTrail = false;
		renderer.BlurAmount = 0.6f;
		renderer.BlurSpacing = 0.5f;
		renderer.BlurOpacity = 0.6f;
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
	/// Plays one of the addon's movement sounds at the player.
	/// </summary>
	SoundHandle Play( string name, float volume, float pitch )
	{
		if ( Volume <= 0f ) return null;

		// The game's own sound lookup: scripts cannot reach the resource library directly.
		var sound = SoundResolver.Get( "sounds/wallrun/" + name + ".sound" );
		if ( sound == null ) return null;

		var handle = Sandbox.Sound.Play( sound, WorldPosition + Vector3.Up * 40f );
		if ( handle == null ) return null;

		handle.Volume = volume * Volume;
		handle.Pitch = pitch;
		return handle;
	}

	float Vary( float amount )
	{
		return 1f + Game.Random.Float( -amount, amount );
	}

	protected override void OnUpdate()
	{
		if ( IsProxy ) return;

		var move = GetComponent<WallrunMove>();
		var controller = GetComponent<PlayerController>();
		if ( !move.IsValid() || !controller.IsValid() || !( controller.Mode is WallrunMove ) )
		{
			Quiet();
			_seen = false;
			return;
		}

		// The first frame only takes the totals as they are, so nothing fires for the past.
		if ( !_seen )
		{
			_seen = true;
			Remember( move );
		}

		float delta = Time.Delta;
		float scale = MathF.Max( 0.1f, move.Scale );
		float pace = move.Speed / scale;
		var velocity = controller.Velocity;
		bool sliding = move.State == WallrunState.Slide;
		bool onWall = move.State == WallrunState.WallRun;

		if ( move.Jumps != _jumps )
		{
			Play( "jump", 0.55f, Vary( 0.06f ) );
		}
		if ( move.DoubleJumps != _doubleJumps )
		{
			Play( "doublejump", 0.8f, Vary( 0.05f ) );
			if ( Particles ) JetBurst( WorldPosition + Vector3.Up * 6f, Vector3.Down, 16 );
		}
		if ( move.WallJumps != _wallJumps )
		{
			Play( "walljump", 0.85f, Vary( 0.05f ) );
			if ( Particles )
			{
				JetBurst( WorldPosition + Vector3.Up * 20f, -move.WallNormal, 12 );
				Puff( WorldPosition + Vector3.Up * 24f, -move.WallNormal, 48f );
			}
		}
		if ( move.HardLands != _hardLands )
		{
			Play( "hardland", 1f, Vary( 0.04f ) );
			if ( Particles ) LandingRing( 7 );
		}
		else if ( move.Lands != _lands )
		{
			float hit = Clamp01( move.LandSpeed / scale / 500f );
			if ( hit > 0.15f ) Play( "land", 0.35f + 0.55f * hit, 1.1f - 0.2f * hit );
			if ( Particles && hit > 0.6f ) LandingRing( 4 );
		}
		if ( move.SlideStarts != _slideStarts )
		{
			Play( "slide_start", 0.8f, Vary( 0.06f ) );
			_slideWait = 0.15f;
			if ( Particles )
			{
				Spray( SparkStartBurst, velocity, pace );
				var ahead = Flat( velocity ).Normal;
				var right = Vector3.Cross( ahead, Vector3.Up );
				Puff( WorldPosition + Vector3.Up * 8f + ahead * 30f + right * 8f, Vector3.Down, 30f );
				Puff( WorldPosition + Vector3.Up * 8f + ahead * 30f - right * 8f, Vector3.Down, 30f );
			}
		}
		if ( move.WallStarts != _wallStarts )
		{
			Play( "wall_start", 0.7f, Vary( 0.06f ) );
		}
		if ( move.Mantles != _mantles )
		{
			Play( "mantle", 0.7f, Vary( 0.05f ) );
		}
		if ( move.Hangs != _hangs )
		{
			Play( "grab", 0.8f, Vary( 0.05f ) );
		}
		Remember( move );

		// The slide's scrape: overlapping plays of one faded clip, so it never clicks or gaps.
		if ( sliding )
		{
			float loud = 0.25f + 0.55f * Clamp01( ( pace - 120f ) / 400f );
			float pitch = 0.85f + 0.35f * Clamp01( pace / SparkFullSpeed );
			_slideWait -= delta;
			if ( _slideWait <= 0f )
			{
				_slideB = _slideA;
				_slideA = Play( "slide_loop", loud, pitch );
				_slideWait = ( SlideLoopLength - SlideLoopOverlap ) / pitch;
			}
			Follow( _slideA, loud );
			Follow( _slideB, loud );
		}
		else
		{
			Hush( _slideA );
			Hush( _slideB );
			_slideA = null;
			_slideB = null;
			_slideWait = 0f;
		}

		// Rushing air once you are properly moving.
		float wind = Clamp01( ( pace - WindMinSpeed ) / ( WindFullSpeed - WindMinSpeed ) );
		if ( wind > 0.02f )
		{
			_windWait -= delta;
			if ( _windWait <= 0f )
			{
				_windB = _windA;
				_windA = Play( "wind_loop", 0.5f * wind, 0.9f + 0.3f * wind );
				_windWait = WindLoopLength - WindLoopOverlap;
			}
			Follow( _windA, 0.5f * wind );
			Follow( _windB, 0.5f * wind );
		}
		else
		{
			Hush( _windA );
			Hush( _windB );
			_windA = null;
			_windB = null;
			_windWait = 0f;
		}

		if ( Particles ) UpdateSparks( sliding, velocity, pace, delta );
	}

	void Remember( WallrunMove move )
	{
		_jumps = move.Jumps;
		_doubleJumps = move.DoubleJumps;
		_wallJumps = move.WallJumps;
		_lands = move.Lands;
		_hardLands = move.HardLands;
		_slideStarts = move.SlideStarts;
		_wallStarts = move.WallStarts;
		_mantles = move.Mantles;
		_hangs = move.Hangs;
	}

	void Follow( SoundHandle handle, float volume )
	{
		if ( handle == null ) return;
		handle.Position = WorldPosition + Vector3.Up * 40f;
		handle.Volume = volume * Volume;
	}

	void Hush( SoundHandle handle )
	{
		if ( handle == null ) return;
		handle.Stop( 0.12f );
	}

	void Quiet()
	{
		Hush( _slideA );
		Hush( _slideB );
		Hush( _windA );
		Hush( _windB );
		_slideA = null;
		_slideB = null;
		_windA = null;
		_windB = null;
		if ( _glow.IsValid() ) _glow.Enabled = false;
	}

	Vector3 Feet( Vector3 velocity )
	{
		var direction = Flat( velocity );
		direction = direction.Length < 1f ? Vector3.Forward : direction.Normal;
		return WorldPosition + direction * FeetForward + Vector3.Up * 2f;
	}

	/// <summary>
	/// Sparks off the boots: streaks thrown up and out that fall, bounce and die, with a flickering glow.
	/// </summary>
	void UpdateSparks( bool sliding, Vector3 velocity, float pace, float delta )
	{
		if ( !_sparks.IsValid() ) return;

		bool hot = sliding && pace >= SparkMinSpeed;
		if ( hot )
		{
			float amount = Clamp01( ( pace - SparkMinSpeed ) / ( SparkFullSpeed - SparkMinSpeed ) );
			_sparkCount += ( SparkRateSlow + ( SparkRateFast - SparkRateSlow ) * amount ) * delta;
			int count = (int)_sparkCount;
			_sparkCount -= count;
			if ( count > 0 ) Spray( count, velocity, pace );
		}
		else
		{
			_sparkCount = 0f;
		}

		// Fade each spark from hot to cool over its life.
		var hotColor = new Color( 1f, 0.7f, 0.3f );
		var coolColor = new Color( 1f, 0.3f, 0.05f );
		foreach ( var spark in _sparks.Particles )
		{
			float life = Clamp01( spark.Age / SparkLifetime );
			float fade = 1f - life * life;
			spark.Color = ( Color.Lerp( hotColor, coolColor, life ) * ( SparkBrightness * fade ) ).WithAlpha( fade );
			spark.Alpha = fade;
		}

		// Jump kit puffs cool from white to blue and thin out.
		if ( _jets.IsValid() )
		{
			var white = new Color( 0.9f, 0.97f, 1f );
			var blue = new Color( 0.2f, 0.55f, 1f );
			foreach ( var jet in _jets.Particles )
			{
				float life = Clamp01( jet.Age / JetLifetime );
				float fade = 1f - life;
				jet.Color = ( Color.Lerp( white, blue, life ) * ( JetBrightness * fade ) ).WithAlpha( fade );
				jet.Alpha = fade;
			}
		}

		if ( _glow.IsValid() )
		{
			_glow.Enabled = hot;
			if ( hot )
			{
				_glow.WorldPosition = Feet( velocity ) + Vector3.Up * 6f;
				_glow.LightColor = new Color( 1f, 0.5f, 0.15f ) * Game.Random.Float( 0.6f, 1.4f );
			}
		}
	}

	void Spray( int count, Vector3 velocity, float pace )
	{
		if ( !_sparks.IsValid() ) return;

		var flat = Flat( velocity );
		var direction = flat.Length < 1f ? Vector3.Forward : flat.Normal;
		var side = Vector3.Cross( direction, Vector3.Up );
		var feet = Feet( velocity );
		float kick = MathF.Max( 0.4f, MathF.Min( 1.3f, pace / SparkFullSpeed ) );

		for ( int i = 0; i < count; i++ )
		{
			// One boot or the other.
			float foot = ( Game.Random.Int( 0, 1 ) == 0 ? -1f : 1f ) * Game.Random.Float( 4f, 10f );
			var position = feet + side * foot + direction * Game.Random.Float( -6f, 6f );
			var thrown = flat * 0.6f
				- direction * ( Game.Random.Float( 40f, 180f ) * kick )
				+ side * ( MathF.Sign( foot ) * Game.Random.Float( 20f, 160f ) * kick )
				+ Vector3.Up * ( Game.Random.Float( 60f, 260f ) * kick );

			var spark = _sparks.Emit( position, 0f );
			if ( spark == null ) break;
			spark.Velocity = thrown;
			spark.Color = new Color( 1f, 0.7f, 0.3f ) * SparkBrightness;
		}
	}

	/// <summary>
	/// A burst from the jump kit: a cone of bright streaks thrown one way.
	/// </summary>
	void JetBurst( Vector3 from, Vector3 direction, int count )
	{
		if ( !_jets.IsValid() ) return;

		var along = direction.Length < 0.1f ? Vector3.Down : direction.Normal;
		for ( int i = 0; i < count; i++ )
		{
			var spread = new Vector3( Game.Random.Float( -1f, 1f ), Game.Random.Float( -1f, 1f ), Game.Random.Float( -1f, 1f ) ) * 0.45f;
			var thrown = ( along + spread ).Normal * Game.Random.Float( 180f, 420f );

			var jet = _jets.Emit( from + spread * 6f, 0f );
			if ( jet == null ) break;
			jet.Velocity = thrown;
			jet.Color = new Color( 0.9f, 0.97f, 1f ) * JetBrightness;
		}
	}

	/// <summary>
	/// Kicks up the surface's own impact effect in a ring round the feet.
	/// </summary>
	void LandingRing( int count )
	{
		float spin = Game.Random.Float( 0f, 360f );
		for ( int i = 0; i < count; i++ )
		{
			var direction = Rotation.FromYaw( spin + 360f * i / count ).Forward;
			Puff( WorldPosition + Vector3.Up * 8f + direction * 14f, Vector3.Down, 30f );
		}
	}

	/// <summary>
	/// The surface's impact effect, where a short trace from a point along a direction hits.
	/// </summary>
	void Puff( Vector3 from, Vector3 direction, float reach )
	{
		var hit = Scene.Trace.Ray( from, from + direction * reach )
			.IgnoreGameObjectHierarchy( GameObject ).WithoutTags( "player", "trigger" ).Run();
		if ( !hit.Hit || hit.Surface == null ) return;

		var prefab = hit.Surface.PrefabCollection.BluntImpact;
		if ( prefab == null ) prefab = hit.Surface.PrefabCollection.BulletImpact;
		if ( prefab == null ) return;

		prefab.Clone( hit.HitPosition + hit.Normal, Rotation.LookAt( hit.Normal ) );
	}

	protected override void OnDestroy()
	{
		Quiet();
	}
}
