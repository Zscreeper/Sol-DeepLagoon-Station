using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;

namespace Content.Server.Database;

public static partial class AccountEconomyOperations
{
    private static async Task<LagoonPayment[]> PaidPeriods(ServerDbContext db, Guid user, CancellationToken cancel)
    {
        var rows = await db.LagoonEconomyRecords.AsNoTracking()
            .Where(p => p.UserId == user && p.Id.StartsWith("payment:")).ToListAsync(cancel);
        // Historical credits on the public supporters list do not confirm a paid interval.
        return rows.Select(Read<LagoonPayment>).Where(p => !p.Historical).ToArray();
    }

    // One step per confirmed renewal extending coverage. A level change can move the
    // paid-through date, but is never a second paid month. Expiry is exclusive.
    private static LagoonBoostySeries BoostySeries(IEnumerable<LagoonPayment> periods)
    {
        var months = 0;
        var start = default(DateTime);
        var term = 1;
        DateTime? through = null;
        foreach (var p in periods.OrderBy(p => p.PaidAt).ThenBy(p => p.PreviousTier).ThenBy(p => p.ExpiresAt))
        {
            var end = p.ExpiresAt ?? p.PaidAt.AddMonths(1);
            var gap = through == null || p.PaidAt > through;
            if (gap || p.PreviousTier == 0 && end > through)
            {
                months = gap ? 1 : months + term;
                start = p.PaidAt;
                // The worker sends AddMonths(n) for a prepaid term. One receipt earns
                // one gift. Calendar months elapsed within that term count for upgrades.
                var duration = (end.Year - start.Year) * 12 + end.Month - start.Month;
                term = p.PreviousTier == 0 && duration is >= 2 and <= 12 && start.AddMonths(duration) == end
                    ? duration : 1;
            }
            if (through == null || end > through)
                through = end;
        }
        return new(months, through, start, term);
    }
}
