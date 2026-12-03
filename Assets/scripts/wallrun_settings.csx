/// <summary>
/// The server's wall run settings. The host owns them and every client reads them, so a feature that
/// is switched off is off for everyone. One of these is made by the host and found by everyone else.
/// They start at their defaults each session: scripts have nowhere to save them.
/// </summary>
[Title( "Wallrun Settings" )]
class WallrunSettings : Component
{
	[Sync( SyncFlags.FromHost )] public bool Movement { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public float SpeedScale { get; set; } = 1.5f;
	[Sync( SyncFlags.FromHost )] public bool FallDamage { get; set; } = false;
	[Sync( SyncFlags.FromHost )] public bool WallRun { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public float WallRunTime { get; set; } = 1f;
	[Sync( SyncFlags.FromHost )] public bool SameWallLock { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool DoubleJump { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool Mantle { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool Slide { get; set; } = true;
	[Sync( SyncFlags.FromHost )] public bool HardLanding { get; set; } = true;

	/// <summary>
	/// Changes one setting. Anyone can ask; the host only does it for admins. Switches are sent as 0 or 1.
	/// </summary>
	[Rpc.Host]
	public void Change( string name, float value )
	{
		if ( !Permissions.Has( Rpc.Caller, Permissions.Admin ) ) return;

		bool on = value > 0.5f;
		string title = "";
		bool changed = false;
		bool number = false;

		if ( name == "movement" ) { title = "Wallrun Movement"; changed = Movement != on; Movement = on; }
		else if ( name == "falldamage" ) { title = "Fall Damage"; changed = FallDamage != on; FallDamage = on; }
		else if ( name == "wallrun" ) { title = "Wall Running"; changed = WallRun != on; WallRun = on; }
		else if ( name == "samewalllock" ) { title = "Same Wall Lock"; changed = SameWallLock != on; SameWallLock = on; }
		else if ( name == "doublejump" ) { title = "Double Jump"; changed = DoubleJump != on; DoubleJump = on; }
		else if ( name == "mantle" ) { title = "Mantling"; changed = Mantle != on; Mantle = on; }
		else if ( name == "slide" ) { title = "Sliding"; changed = Slide != on; Slide = on; }
		else if ( name == "hardlanding" ) { title = "Hard Landing"; changed = HardLanding != on; HardLanding = on; }
		else if ( name == "speedscale" )
		{
			value = MathF.Max( 0.5f, MathF.Min( 3f, value ) );
			title = "Speed Scale";
			number = true;
			changed = SpeedScale != value;
			SpeedScale = value;
		}
		else if ( name == "wallruntime" )
		{
			value = MathF.Max( 0.25f, MathF.Min( 10f, value ) );
			title = "Wall Run Length";
			number = true;
			changed = WallRunTime != value;
			WallRunTime = value;
		}

		if ( !changed ) return;

		// Worded like the game's own "setting changed" line, so it sits with them in chat.
		string shown = number ? MathF.Round( value, 2 ).ToString() : ( on ? "On" : "Off" );
		Announce( "⚙️ Wall Run: " + title + " set to " + shown );
	}

	/// <summary>
	/// Puts a line in everyone's chat. Only the host can send it.
	/// </summary>
	[Rpc.Broadcast( NetFlags.HostOnly )]
	void Announce( string text )
	{
		Sandbox.Platform.Chat.AddText( text );
	}
}

/// <summary>
/// What the settings page shows: one row per setting. Reading a row reads the shared settings;
/// changing one asks the host to change it.
/// </summary>
class WallrunSettingsRows
{
	public WallrunSettings Settings { get; set; }

	[Property, Title( "Wallrun Movement" ), Description( "Off puts everyone back on normal movement." ), Order( 0 )]
	public bool Movement
	{
		get { return Settings.Movement; }
		set { Settings.Change( "movement", value ? 1f : 0f ); }
	}

	[Property, Title( "Speed Scale" ), Description( "Multiplies every speed, height and gravity." ), Range( 0.5f, 3f ), Step( 0.1f ), Order( 1 )]
	public float SpeedScale
	{
		get { return Settings.SpeedScale; }
		set { Settings.Change( "speedscale", value ); }
	}

	[Property, Title( "Fall Damage" ), Description( "Off, players never take fall damage while this movement is on." ), Order( 2 )]
	public bool FallDamage
	{
		get { return Settings.FallDamage; }
		set { Settings.Change( "falldamage", value ? 1f : 0f ); }
	}

	[Property, Group( "Wall Running" ), Title( "Wall Running" ), Description( "Players can run along walls and jump off them." ), Order( 10 )]
	public bool WallRun
	{
		get { return Settings.WallRun; }
		set { Settings.Change( "wallrun", value ? 1f : 0f ); }
	}

	[Property, Group( "Wall Running" ), Title( "Wall Run Length" ), Description( "Multiplies how long a wall run lasts before you slide off. 1 is 1.75 seconds." ), Range( 0.25f, 10f ), Step( 0.25f ), Order( 11 )]
	public float WallRunTime
	{
		get { return Settings.WallRunTime; }
		set { Settings.Change( "wallruntime", value ); }
	}

	[Property, Group( "Wall Running" ), Title( "Same Wall Lock" ), Description( "The wall you last left cannot be run on again until you touch the ground or another wall." ), Order( 12 )]
	public bool SameWallLock
	{
		get { return Settings.SameWallLock; }
		set { Settings.Change( "samewalllock", value ? 1f : 0f ); }
	}

	[Property, Group( "Moves" ), Title( "Double Jump" ), Description( "A second jump in the air." ), Order( 20 )]
	public bool DoubleJump
	{
		get { return Settings.DoubleJump; }
		set { Settings.Change( "doublejump", value ? 1f : 0f ); }
	}

	[Property, Group( "Moves" ), Title( "Mantling" ), Description( "Climbing onto ledges and hanging from them." ), Order( 21 )]
	public bool Mantle
	{
		get { return Settings.Mantle; }
		set { Settings.Change( "mantle", value ? 1f : 0f ); }
	}

	[Property, Group( "Moves" ), Title( "Sliding" ), Description( "Crouching at speed slides, and landing into a slide keeps your speed." ), Order( 22 )]
	public bool Slide
	{
		get { return Settings.Slide; }
		set { Settings.Change( "slide", value ? 1f : 0f ); }
	}

	[Property, Group( "Moves" ), Title( "Hard Landing" ), Description( "Landing from a fast fall leaves you unable to move for a moment." ), Order( 23 )]
	public bool HardLanding
	{
		get { return Settings.HardLanding; }
		set { Settings.Change( "hardlanding", value ? 1f : 0f ); }
	}
}

/// <summary>
/// The Wall Run page in the settings menu, under Server. Admins only.
/// </summary>
[Title( "Wall Run" ), Group( "#spawnmenu.utility.group.server" ), Order( 50 )]
class WallrunPage : UtilityPage
{
	UISheet _sheet;

	public override bool IsPageVisible()
	{
		return Permissions.Has( Connection.Local, Permissions.Admin );
	}

	public override void Tick()
	{
		base.Tick();
		if ( _sheet.IsValid() ) return;

		// The settings arrive from the host, so they may not be here on the first frame.
		WallrunSettings settings = null;
		foreach ( var found in Game.ActiveScene.GetAllComponents<WallrunSettings>() ) settings = found;
		if ( !settings.IsValid() ) return;

		var rows = new WallrunSettingsRows();
		rows.Settings = settings;

		AddClass( "page" );
		_sheet = new UISheet();
		_sheet.Target = rows;
		_sheet.PropertyFilter = UISheet.PropertiesAndButtons;
		AddChild( _sheet );
	}
}
