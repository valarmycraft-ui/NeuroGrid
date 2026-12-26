using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using NeuroGrid.Core;
using UnityEngine;

namespace NeuroGrid.App {
  /// <summary>What is known about the inside of a folder without entering it.</summary>
  sealed class CrateInsight {
    /// <summary>Null until it was read for the first time.</summary>
    public Glimpse Glimpse;
    /// <summary>Why it could not be read.</summary>
    public FileTrouble Trouble;
    public bool Stale = true, Asked;
    public long Used;
    public bool Known => Glimpse != null && Trouble == null;
  }

  /// <summary>
  /// Looks into folders for the crates that need it, few at a time and only one level deep. Keeps the answers, so that returning to a room
  /// shows them at once, and shows old ones until the new ones are there.
  /// </summary>
  sealed class CrateInsights {
    const int AtOnce = 2, Kept = 600;
    readonly Dictionary<string, CrateInsight> all = new Dictionary<string, CrateInsight>(Paths.Precise);
    CancellationTokenSource stop = new CancellationTokenSource();
    int running;
    long clock;

    /// <summary>A folder is known better than before.</summary>
    public event Action<string> Changed;
    /// <summary>Whether another question may be asked now.</summary>
    public bool Free => running < AtOnce;

    public CrateInsight Of(string folder) {
      if (!all.TryGetValue(folder, out var insight)) {
        if (all.Count >= Kept) Forget();
        all[folder] = insight = new CrateInsight();
      }
      insight.Used = ++clock;
      return insight;
    }

    void Forget() {
      var used = new List<long>();
      foreach (var pair in all) used.Add(pair.Value.Used);
      used.Sort();
      var limit = used[used.Count / 4];
      var gone = new List<string>();
      foreach (var pair in all) if (pair.Value.Used <= limit && !pair.Value.Asked) gone.Add(pair.Key);
      foreach (var folder in gone) all.Remove(folder);
    }

    /// <summary>Something in the folder changed. It is looked at again as soon as somebody asks.</summary>
    public void Spoil(string folder) {
      foreach (var pair in all) if (Paths.Same(pair.Key, folder)) pair.Value.Stale = true;
    }

    public void SpoilAll() {
      foreach (var pair in all) pair.Value.Stale = true;
    }

    /// <summary>Whoever left the room does not wait for its slow folders any more.</summary>
    public void Cancel() {
      if (running == 0) return;
      stop.Cancel();
      stop = new CancellationTokenSource();
      running = 0;
      foreach (var pair in all) pair.Value.Asked = false;
    }

    public void Ask(string folder) {
      var insight = Of(folder);
      if (insight.Asked) return;
      (insight.Asked, insight.Stale) = (true, false);
      running++;
      var token = stop.Token;
      var hidden = Ng.Settings.ShowHidden;
      Disk.Glimpse(folder, token, hidden).ContinueWith(task => Main.Post(() => {
        // The numbers of a cancelled question were already put right by Cancel.
        if (token.IsCancellationRequested) return;
        running--;
        insight.Asked = false;
        if (task.IsFaulted) insight.Trouble = task.Exception.InnerException as FileTrouble ?? new FileTrouble(Core.Trouble.Other, task.Exception.InnerException?.Message ?? "");
        else (insight.Glimpse, insight.Trouble) = (task.Result, null);
        Changed?.Invoke(folder);
      }), TaskContinuationOptions.ExecuteSynchronously);
    }

    public void Dispose() => stop.Cancel();
  }
}
