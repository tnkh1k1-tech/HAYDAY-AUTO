using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal sealed class ShopSnapshot
{
    public ShopSnapshot(Size phoneSize, ShopSlot[] slots, Size scanSize = default, byte[] pixels = null)
    {
        PhoneSize = phoneSize;
        Slots = slots;
        ScanSize = scanSize;
        Pixels = pixels;
        GridComplete = ShopSlotDetector.HasCompleteGrid(slots, scanSize);
    }

    public Size PhoneSize { get; }
    public ShopSlot[] Slots { get; }
    public Size ScanSize { get; }
    public byte[] Pixels { get; }
    public bool GridComplete { get; }

    public ShopSnapshot TryUpdateListing(Size phoneSize, Size scanSize, byte[] currentPixels, ShopSlot target,
        ShopSlot listing)
    {
        if (!GridComplete || PhoneSize != phoneSize || ScanSize != scanSize || Pixels == null || listing.State != ShopSlotState.Wheat ||
            !ShopSlotDetector.IsSameSlot(target, listing)) return null;

        var index = Array.IndexOf(Slots, target);
        if (index < 0) return null;
        var frame = new Rectangle(Point.Empty, scanSize);
        for (var i = 0; i < Slots.Length; i++)
        {
            if (i == index) continue;
            var slot = Slots[i];

            var dx = (int)Math.Ceiling(70 * slot.Scale);
            var dy = (int)Math.Ceiling(75 * slot.Scale);
            var tile = Rectangle.Intersect(frame, Rectangle.FromLTRB(slot.Center.X - dx, slot.Center.Y - dy,
                slot.Center.X + dx + 1, slot.Center.Y + dy + 1));
            if (!ShopSweep.HasSettled(Pixels, currentPixels, scanSize.Width, tile)) return null;
        }

        var updated = (ShopSlot[])Slots.Clone();
        updated[index] = listing;
        var snapshot = new ShopSnapshot(phoneSize, updated, scanSize, currentPixels);
        return snapshot.GridComplete ? snapshot : null;
    }
}

internal static class WheatSaleBatch
{
    public const int TransitionChecks = 5;
    public const int DefaultPace = 3;

    public static int CollectToOpenDelay(int pace, bool fastUsb, bool retry)
    {
        if (!fastUsb) return retry ? 75 : Math.Max(30, (75 + pace - 1) / pace);
        if (retry) return 115;
        return pace == 3 ? 80 : pace == 2 ? 95 : 115;
    }

    public static IReadOnlyList<int> ProbeTimes(int[] times, int attempts, int pace)
    {
        var schedule = new List<int>(attempts);
        for (var i = 0; i < attempts; i++)
        {
            if (i > 0)
            {
                var start = times[i - 1];
                var gap = times[i] - start;
                // Add earlier reads without losing any original checkpoint.
                var segments = Math.Min(pace, Math.Max(1, gap / 16));
                for (var segment = 1; segment < segments; segment++)
                    schedule.Add(start + gap * segment / segments);
            }
            schedule.Add(times[i]);
        }
        return schedule;
    }

    public static Task WaitBeforeTransitionCheck(int attempt, CancellationToken token, int elapsedMilliseconds = 0)
    {
        var delay = attempt == 0 ? 40 : attempt == 1 ? 85 : 200;
        return Task.Delay(Math.Max(0, delay - elapsedMilliseconds), token);
    }

    public static async Task<ShopSnapshot> Run(Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scan,
        Func<ShopSlot, ShopSnapshot, CancellationToken, Task<ShopSnapshot>> sell,
        Action<int> reportConfirmed, CancellationToken token, ShopSnapshot initial = null,
        Func<ShopSlot, bool> eligible = null, Action<ShopSlot> onListed = null, int maxConfirmed = int.MaxValue,
        Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scanAfterAction = null, bool advanceAfterTap = false)
    {
        bool CanAct(ShopSlot slot) => (slot.State == ShopSlotState.Empty || slot.State == ShopSlotState.Sold) &&
            (eligible == null || eligible(slot));
        var snapshot = initial ?? await scan(null, token);
        var confirmed = new List<ShopSlot>();
        var screenSize = snapshot.PhoneSize;
        var confirmScan = scanAfterAction ?? scan;
        var refreshBeforeMove = false;
        while (confirmed.Count < maxConfirmed)
        {
            token.ThrowIfCancellationRequested();
            var slot = FindRemaining(snapshot, confirmed, CanAct);
            for (var attempt = 0; attempt < 2 && slot == null && (refreshBeforeMove || !snapshot.GridComplete); attempt++)
            {
                await Task.Delay(attempt == 0 && confirmed.Count > 0 ? 40 : 200, token);
                snapshot = await ScanSameScreen(scan, confirmed.LastOrDefault(), screenSize, token);
                refreshBeforeMove = false;
                slot = FindRemaining(snapshot, confirmed, CanAct);
            }
            if (slot == null)
            {
                if (snapshot.Slots.Any(CanAct))
                    throw new InvalidOperationException("Một ô vừa xử lý xuất hiện lại. Anh kiểm tra quầy trước khi chạy tiếp.");
                return snapshot;
            }

            var afterAction = await sell(slot, snapshot, token);
            if (advanceAfterTap) refreshBeforeMove = true;
            else snapshot = await ConfirmListing(confirmScan, slot, screenSize, token, afterAction);
            confirmed.Add(slot);
            onListed?.Invoke(slot);
            reportConfirmed(confirmed.Count);
        }
        return snapshot;
    }

    private static ShopSlot FindRemaining(ShopSnapshot snapshot, List<ShopSlot> confirmed, Func<ShopSlot, bool> canAct) =>
        snapshot.Slots.Where(item => canAct(item) &&
            !confirmed.Any(previous => ShopSlotDetector.IsSameSlot(previous, item)))
            .OrderByDescending(item => item.State == ShopSlotState.Sold).FirstOrDefault();

    private static async Task<ShopSnapshot> ConfirmListing(
        Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scan,
        ShopSlot target, Size screenSize, CancellationToken token, ShopSnapshot afterAction)
    {
        for (var attempt = 0; attempt < TransitionChecks; attempt++)
        {
            token.ThrowIfCancellationRequested();
            var snapshot = afterAction;
            afterAction = null;
            if (snapshot == null)
            {
                await WaitBeforeTransitionCheck(attempt, token);
                snapshot = await scan(target, token);
            }
            RequireSameScreen(snapshot, screenSize);
            if (ConfirmsListing(snapshot, target)) return snapshot;
        }
        throw new InvalidOperationException("Chưa xác nhận được lô vừa đăng. Anh kiểm tra quầy trước khi tiếp tục.");
    }

    public static bool ConfirmsListing(ShopSnapshot snapshot, ShopSlot target) =>
        snapshot.Slots.Any(slot => ShopSlotDetector.IsSameSlot(target, slot) &&
            (slot.State == ShopSlotState.Wheat || slot.State == ShopSlotState.Sold));

    private static async Task<ShopSnapshot> ScanSameScreen(
        Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scan,
        ShopSlot anchor, Size screenSize, CancellationToken token)
    {
        var snapshot = await scan(anchor, token);
        RequireSameScreen(snapshot, screenSize);
        return snapshot;
    }

    private static void RequireSameScreen(ShopSnapshot snapshot, Size screenSize)
    {
        if (snapshot.PhoneSize != screenSize)
            throw new InvalidOperationException("Màn hình điện thoại đã đổi kích thước trong lúc bán.");
    }
}
