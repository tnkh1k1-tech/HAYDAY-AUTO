using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

internal sealed class ShopSnapshot
{
    public ShopSnapshot(Size phoneSize, ShopSlot[] slots)
    {
        PhoneSize = phoneSize;
        Slots = slots;
    }

    public Size PhoneSize { get; }
    public ShopSlot[] Slots { get; }
}

internal static class WheatSaleBatch
{
    public static async Task Run(Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scan,
        Func<ShopSlot, Size, CancellationToken, Task> sell,
        Action<int> reportConfirmed, CancellationToken token)
    {
        var snapshot = await scan(null, token);
        var confirmed = new List<ShopSlot>();
        var screenSize = snapshot.PhoneSize;
        while (true)
        {
            token.ThrowIfCancellationRequested();
            var slot = snapshot.Slots.FirstOrDefault(item => item.State == ShopSlotState.Empty &&
                !confirmed.Any(previous => ShopSlotDetector.IsSameSlot(previous, item)));
            if (slot == null)
            {
                if (snapshot.Slots.Any(item => item.State == ShopSlotState.Empty))
                    throw new InvalidOperationException("Một ô đã xử lý vừa trống trở lại. Anh kiểm tra quầy trước khi chạy tiếp.");
                return;
            }

            await sell(slot, screenSize, token);
            snapshot = await ConfirmSale(scan, slot, screenSize, token);
            confirmed.Add(slot);
            reportConfirmed(confirmed.Count);
        }
    }

    private static async Task<ShopSnapshot> ConfirmSale(
        Func<ShopSlot, CancellationToken, Task<ShopSnapshot>> scan,
        ShopSlot target, Size screenSize, CancellationToken token)
    {
        for (var attempt = 0; attempt < 4; attempt++)
        {
            await Task.Delay(250, token);
            var snapshot = await scan(target, token);
            if (snapshot.PhoneSize != screenSize)
                throw new InvalidOperationException("Màn hình điện thoại đã đổi kích thước trong lúc bán.");

            var sameSlot = snapshot.Slots.FirstOrDefault(slot => ShopSlotDetector.IsSameSlot(target, slot));
            if (sameSlot != null && (sameSlot.State == ShopSlotState.Wheat || sameSlot.State == ShopSlotState.Sold))
                return snapshot;
        }
        throw new InvalidOperationException("Chưa xác nhận được lô vừa đăng. Anh kiểm tra quầy trước khi tiếp tục.");
    }
}
