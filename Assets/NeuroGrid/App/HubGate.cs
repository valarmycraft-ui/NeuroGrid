using NeuroGrid.Core;
using UnityEngine;
using Object = UnityEngine.Object;

namespace NeuroGrid.App {
  /// <summary>A gate of the hub: a drive or share behind a pointed arch, or the way out. How full it is shows on the ring in its opening.</summary>
  sealed class HubGate : HubThing {
    public const float Width = 1.5f, Height = 2.65f;
    const float Frame = 0.22f, RingSize = 0.9f, RaiseSeconds = 0.7f;
    /// <summary>From here on a drive counts as nearly full, if less than NearlyFree bytes are left as well.</summary>
    const float NearlyFull = 0.92f;
    const long NearlyFree = 60L << 30;

    static readonly int Tint = Shader.PropertyToID("_Tint"), Glow = Shader.PropertyToID("_Glow"), Size = Shader.PropertyToID("_Size"), Open = Shader.PropertyToID("_Open"), Ink = Shader.PropertyToID("_Ink"),
      Used = Shader.PropertyToID("_Used"), Icon_ = Shader.PropertyToID("_Icon"), HotId = Shader.PropertyToID("_Hot"), MeantId = Shader.PropertyToID("_Meant"), Dim = Shader.PropertyToID("_Dim"), On = Shader.PropertyToID("_On"), Fade = Shader.PropertyToID("_Fade");
    static Mesh arch, opening;

    public Host Host { get; private set; }
    public bool IsExit => Host == null;
    public readonly Transform At;
    readonly Material metal, portal, ring, beam;
    readonly Transform seal;
    readonly Tag sign, about;
    float hot, meant, open, raised;
    bool settled, away;
    string counted;

    /// <summary>`host` null for the way out.</summary>
    public HubGate(Hub hub, Host host, Transform parent, bool now) : base(hub) {
      if (arch == null) (arch, opening) = (Shapes.Arch(Width, Height, Frame), Shapes.Opening(Width, Height));
      At = new GameObject("Tor").transform;
      At.SetParent(parent, false);
      (metal, portal, ring, beam) = (Look.Material("Metal"), Look.Material("Portal"), Look.Material("HubRing"), Look.Material("HubBeam"));
      Shapes.Show("Bogen", arch, metal, At);
      Shapes.Show("Durchgang", opening, portal, At);
      portal.SetVector(Size, new Vector4(Width, Height, 0, 0));
      seal = Shapes.Show("Siegel", Shapes.Board(), ring, At).transform;
      seal.localScale = Vector3.one * RingSize;
      var way = Shapes.Show("Weg", Shapes.Plate(), beam, At).transform;
      const float from = 2.35f, to = Hub.GateRadius - 0.25f;
      way.localPosition = new Vector3(0, 0.006f, (from + to) / 2 - Hub.GateRadius);
      way.localScale = new Vector3(0.7f, 1, to - from);
      beam.SetVector(Size, new Vector4(0.7f, to - from, 0, 0));
      sign = new Tag(() => Title, default) { Size = 0.125f, MaxWidth = 1.7f, Weight = 4, Range = 20 };
      // On its own, as the notes of a sign are too small to be read from the middle of the hall.
      about = new Tag(() => Note, default) { Size = 0.108f, MaxWidth = 1.7f, Weight = 4, Range = 20 };
      raised = now || Look.Reduced ? 1 : 0;
      Set(host);
    }

    public void Set(Host host) {
      Host = host;
      counted = null;
      if (host != null) Entry = new Entry { Path = host.Path, Name = Disk.Title(host), IsFolder = true };
      var tint = Color;
      metal.SetColor(Tint, tint);
      portal.SetColor(Tint, tint);
      beam.SetColor(Tint, tint);
      ring.SetColor(Tint, tint);
      ring.SetColor(Ink, IsExit ? Look.Red : Tight ? Look.Orange : Look.Gold);
      ring.SetFloat(Used, IsExit ? 1 : Share);
      ring.SetFloat(Icon_, (float)Icon);
      sign.Color = Ready ? Look.White : Look.Quiet;
      sign.Words = () => Title;
      about.Color = !IsExit && Tight ? Look.Orange : Look.Quiet;
      about.Words = () => Note;
      settled = false;
    }

    public void Place(float yaw) {
      At.localRotation = Quaternion.Euler(0, yaw, 0);
      At.localPosition = At.localRotation * Vector3.forward * Hub.GateRadius;
      settled = false;
    }

    /// <summary>The light of the room behind it. What kind of drive it is, the symbol tells.</summary>
    Color Color => IsExit ? Look.Red : Look.ToneOf(Host.Path);

    public override bool Ready => IsExit || Host.Ready;
    float Share => Host.Total > 0 && Host.Free >= 0 ? 1 - Host.Free / (float)Host.Total : -1;
    bool Tight => Share > NearlyFull && Host.Free < NearlyFree;

    public override Icon Icon => IsExit ? Icon.Power : Icons.For(Host.Kind);
    public override string Title => IsExit ? "Jack Out" : Disk.Title(Host);
    string Note => IsExit ? L.T("NeuroGrid beenden", "End NeuroGrid") : !Host.Ready ? Why : Share < 0 ? KindName : Tight ? L.T("Fast voll: ", "Nearly full: ") + Space : Space;
    string Space => L.T($"{Format.Size(Host.Free)} frei von {Format.Size(Host.Total)}", $"{Format.Size(Host.Free)} free of {Format.Size(Host.Total)}");
    string Why => Host.Kind switch {
      HostKind.Optical => L.T("Keine Disc eingelegt", "No disc inserted"),
      HostKind.Removable => L.T("Kein Medium eingelegt", "No medium inserted"),
      HostKind.Fixed => L.T("Nicht bereit", "Not ready"),
      _ => L.T("Nicht erreichbar", "Cannot be reached"),
    };
    string KindName => Host.Kind switch {
      HostKind.Fixed => L.T("Festplatte im PC", "Drive in the PC"),
      HostKind.Removable => L.T("USB-Laufwerk", "USB drive"),
      HostKind.Optical => L.T("Disc-Laufwerk", "Disc drive"),
      HostKind.Network => L.T("Netzlaufwerk", "Network drive"),
      _ => L.T("Netzwerkordner", "Network folder"),
    };
    public override string About => IsExit ? L.T("Hier geht es zurück an den Schreibtisch.", "This is the way back to your desk.")
      : KindName + " · " + (!Host.Ready ? Why : Share < 0 ? Host.Path : Space) + (counted == null ? "" : "\n" + counted);

    /// <summary>What lies directly in it, once that is known.</summary>
    public void Count(Glimpse glimpse) => counted = Counted(glimpse.Folders, glimpse.Files);

    protected override Vector3 Middle => seal.position;
    /// <summary>Where the button for entering belongs.</summary>
    public Vector3 ButtonAt => At.TransformPoint(0, Hub.Lowered(0.86f, 0.16f), -0.3f);

    public override bool Meets(Ray ray, out float distance) {
      distance = float.PositiveInfinity;
      if (raised < 1 || !new Plane(At.forward, At.position).Raycast(ray, out var far)) return false;
      var at = At.InverseTransformPoint(ray.GetPoint(far));
      if (at.y < 0 || at.y > Height + Frame || Mathf.Abs(at.x) > Width / 2 + Frame) return false;
      distance = far;
      return true;
    }

    public void Update(float dt) {
      var (h, m, o) = (Hot ? 1 : 0, IsMeant ? 1 : 0, Ready ? 1 : 0.12f);
      if (settled && h == hot && m == meant && o == open && raised == 1) return;
      raised = Mathf.Min(1, raised + dt / RaiseSeconds);
      (hot, meant, open) = (Ease(hot, h, dt), Ease(meant, m, dt), Ease(open, raised < 1 ? 0 : o, dt));
      settled = true;
      var dim = Ready ? 1 : 0.28f;
      metal.SetFloat(Glow, dim * (0.62f + 0.35f * hot + 0.75f * meant));
      portal.SetFloat(Open, open);
      portal.SetFloat(Glow, 0.72f + 0.25f * hot + 0.35f * meant);
      ring.SetFloat(HotId, hot);
      ring.SetFloat(MeantId, meant);
      ring.SetFloat(Dim, Ready ? 0 : 1);
      ring.SetFloat(Fade, raised);
      beam.SetFloat(On, dim * raised);
      beam.SetFloat(MeantId, meant);
      // It rises out of the floor. The floor hides what is still below.
      var up = 1 - raised;
      At.localPosition = new Vector3(At.localPosition.x, -up * up * (Height + 0.4f), At.localPosition.z);
      seal.localPosition = new Vector3(0, Hub.Lowered(1.98f, 0.2f), -0.24f - 0.05f * meant);
      sign.At = At.TransformPoint(0, Hub.Lowered(1.36f, 0.16f), -0.3f);
      about.At = At.TransformPoint(0, Hub.Lowered(1.175f, 0.16f), -0.3f);
      sign.Shown = about.Shown = raised >= 1 && !away;
    }

    /// <summary>Signs do not hang on a parent, so they have to be told.</summary>
    public void Hide(bool hidden) {
      away = hidden;
      sign.Shown = about.Shown = !hidden && raised >= 1;
      settled = false;
      if (hidden) Rest();
    }

    public override void Dispose() {
      sign.Dispose();
      about.Dispose();
      foreach (var material in new[] { metal, portal, ring, beam }) Object.Destroy(material);
      Object.Destroy(At.gameObject);
    }
  }
}
