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
}

internal static class WheatSaleBatch
{
    public const int TransitionChecks = 5;

    public static Task WaitBeforeTransitionCheck(int attempt, CancellationToken token) =>
        Task.Delay(attempt == 0 ? 40 : attempt == 1 ? 85 : 200, token);

    public static Task<ShopSnapshot> Run(Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scan,
        Func<ShopSlot, Size, CancellationToken, Task<ShopSnapshot>> sell,
        Action<int> reportConfirmed, CancellationToken token, ShopSnapshot initial = null,
        Func<ShopSlot, bool> eligible = null, Action<ShopSlot> onListed = null, int maxConfirmed = int.MaxValue,
        Func<ShopSlot, Size, CancellationToken, Task<ShopSnapshot>> collectBeforeSale = null, Action reportCollected = null,
        Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scanAfterAction = null) =>
        ProcessView(scan, sell, reportConfirmed, ShopSlotState.Empty, token, initial, eligible, onListed, maxConfirmed,
            collectBeforeSale, reportCollected, scanAfterAction);

    public static Task<ShopSnapshot> Collect(Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scan,
        Func<ShopSlot, Size, CancellationToken, Task<ShopSnapshot>> collect,
        Action<int> reportConfirmed, CancellationToken token, ShopSnapshot initial = null,
        Func<ShopSlot, bool> eligible = null, Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scanAfterAction = null) =>
        ProcessView(scan, collect, reportConfirmed, ShopSlotState.Sold, token, initial, eligible, null, int.MaxValue,
            scanAfterAction: scanAfterAction);

    private static async Task<ShopSnapshot> ProcessView(Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scan,
        Func<ShopSlot, Size, CancellationToken, Task<ShopSnapshot>> act,
        Action<int> reportConfirmed, ShopSlotState targetState, CancellationToken token, ShopSnapshot initial,
        Func<ShopSlot, bool> eligible, Action<ShopSlot> onListed, int maxConfirmed,
        Func<ShopSlot, Size, CancellationToken, Task<ShopSnapshot>> collectBeforeSale = null, Action reportCollected = null,
        Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scanAfterAction = null)
    {
        bool CanAct(ShopSlot slot) => (slot.State == targetState || (collectBeforeSale != null && slot.State == ShopSlotState.Sold)) &&
            (eligible == null || eligible(slot));
        var snapshot = initial ?? await scan(null, token);
        var confirmed = new List<ShopSlot>();
        var screenSize = snapshot.PhoneSize;
        var confirmScan = scanAfterAction ?? scan;
        while (confirmed.Count < maxConfirmed)
        {
            token.ThrowIfCancellationRequested();
            var slot = FindRemaining(snapshot, confirmed, CanAct, collectBeforeSale != null);
            for (var attempt = 0; attempt < 2 && slot == null && !snapshot.GridComplete; attempt++)
            {
                // A confirmed action already waited for the shop to return. Check for more slots sooner.
                await Task.Delay(attempt == 0 && confirmed.Count > 0 ? 40 : 200, token);
                snapshot = await ScanSameScreen(scan, confirmed.LastOrDefault(), screenSize, token);
                slot = FindRemaining(snapshot, confirmed, CanAct, collectBeforeSale != null);
            }
            if (slot == null)
            {
                if (snapshot.Slots.Any(CanAct))
                    throw new InvalidOperationException("Một ô vừa xử lý xuất hiện lại. Anh kiểm tra quầy trước khi chạy tiếp.");
                return snapshot;
            }

            if (collectBeforeSale != null && slot.State == ShopSlotState.Sold)
            {
                var afterCollection = await collectBeforeSale(slot, screenSize, token);
                var cleared = await ConfirmAction(confirmScan, slot, screenSize, token, afterCollection);
                slot = cleared.Slots.First(item => item.State == ShopSlotState.Empty && ShopSlotDetector.IsSameSlot(slot, item));
                reportCollected?.Invoke();
                token.ThrowIfCancellationRequested();
            }

            var afterAction = await act(slot, screenSize, token);
            snapshot = await ConfirmAction(confirmScan, slot, screenSize, token, afterAction);
            confirmed.Add(slot);
            onListed?.Invoke(slot);
            reportConfirmed(confirmed.Count);
        }
        return snapshot;
    }

    private static ShopSlot FindRemaining(ShopSnapshot snapshot, List<ShopSlot> confirmed, Func<ShopSlot, bool> canAct,
        bool preferSold) => snapshot.Slots.Where(item => canAct(item) &&
            !confirmed.Any(previous => ShopSlotDetector.IsSameSlot(previous, item)))
            .OrderByDescending(item => preferSold && item.State == ShopSlotState.Sold).FirstOrDefault();

    private static async Task<ShopSnapshot> ConfirmAction(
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
            if (ConfirmsAction(snapshot, target)) return snapshot;
        }
        throw new InvalidOperationException(target.State == ShopSlotState.Sold
            ? "Chưa xác nhận ô vừa thu tiền đã trống. Anh kiểm tra quầy trước khi tiếp tục."
            : "Chưa xác nhận được lô vừa đăng. Anh kiểm tra quầy trước khi tiếp tục.");
    }

    public static bool ConfirmsAction(ShopSnapshot snapshot, ShopSlot target) =>
        snapshot.Slots.Any(slot => ShopSlotDetector.IsSameSlot(target, slot) &&
            (target.State == ShopSlotState.Sold ? slot.State == ShopSlotState.Empty :
                slot.State == ShopSlotState.Wheat || slot.State == ShopSlotState.Sold));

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
