using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using System.Globalization;
using QuestPDF.Fluent;
using QuestPDF.Helpers;
using QuestPDF.Infrastructure;
using RealEstateInvestment.Data;
using RealEstateInvestment.Enums;
using RealEstateInvestment.Models;
using System.Linq;

namespace RealEstateInvestment.Services
{
    public interface IMonthlyReportService
    {
        Task<bool> GenerateAndSendMonthlyReportAsync(Guid userId, DateTime periodStart);
    }

    public class MonthlyReportService : IMonthlyReportService
    {
        private readonly AppDbContext _db;
        private readonly EmailService _email;
        private readonly ILogger<MonthlyReportService> _logger;
        private readonly IMemoryCache? _commentaryCache;

        public MonthlyReportService(AppDbContext db, EmailService email, ILogger<MonthlyReportService> logger, IMemoryCache? commentaryCache = null)
        {
            _db = db;
            _email = email;
            _logger = logger;
            _commentaryCache = commentaryCache;

            // QuestPDF: Community лицензия
            QuestPDF.Settings.License = LicenseType.Community;
        }

        private const string EmailPending = "MonthlyReportEmailPending";
        private const string EmailSubmitted = "MonthlyReportEmailSubmitted";
        private const string EmailFailed = "MonthlyReportEmailFailed";

        private readonly record struct EmailSubmissionClaim(Guid Id, bool ShouldSend);

        public async Task<bool> GenerateAndSendMonthlyReportAsync(Guid userId, DateTime periodStart)
        {
            Guid? pendingSubmissionId = null;
            try
            {
                var periodEnd = periodStart.AddMonths(1).AddTicks(-1);

                var user = await _db.Users.FindAsync(userId);
                if (user == null || string.IsNullOrWhiteSpace(user.Email))
                {
                    _logger.LogWarning("Monthly report: user {UserId} not found or no email.", userId);
                    return true;
                }

                // === 1) Все транзакции до конца периода ===
                var allTx = await _db.UserTransactions
                    .Where(t => t.UserId == userId && t.Timestamp <= periodEnd)
                    .OrderBy(t => t.Timestamp)
                    .ToListAsync();

                // === 2) Истории: общий/капитал/аренда ===
                var assetMap = new SortedDictionary<string, decimal>();  // общий (equity + rent)
                var equityMap = new SortedDictionary<string, decimal>(); // без аренды
                var rentMap = new SortedDictionary<string, decimal>();   // только аренда

                decimal runningTotalAll = 0m;
                decimal runningEquity = 0m;
                decimal runningRent = 0m;
                decimal totalRentForPeriod = 0m;

                foreach (var tx in allTx)
                {
                    var dateStr = tx.Timestamp.ToString("yyyy-MM-dd");

                    var deltaAll = tx.Type switch
                    {
                        TransactionType.Deposit => tx.Amount,
                        TransactionType.ShareMarketSell => tx.Amount,
                        TransactionType.RentIncome => tx.Amount,
                        TransactionType.Investment => -tx.Amount,
                        TransactionType.Withdrawal => -tx.Amount,
                        TransactionType.Buyback => -tx.Amount,
                        TransactionType.ShareMarketBuy => -tx.Amount,
                        TransactionType.CancelListingFee or TransactionType.ShareMarketFee => -tx.Amount,
                        TransactionType.InvestmentRefund or TransactionType.WithdrawalRefund or TransactionType.ReferralReward or TransactionType.ClubFeeIncome => tx.Amount,
                        _ => 0m
                    };
                    runningTotalAll += deltaAll;

                    var deltaEquity = tx.Type switch
                    {
                        TransactionType.Deposit => tx.Amount,
                        TransactionType.ShareMarketSell => tx.Amount,
                        TransactionType.Investment => -tx.Amount,
                        TransactionType.Withdrawal => -tx.Amount,
                        TransactionType.Buyback => -tx.Amount,
                        TransactionType.ShareMarketBuy => -tx.Amount,
                        TransactionType.CancelListingFee or TransactionType.ShareMarketFee => -tx.Amount,
                        TransactionType.InvestmentRefund or TransactionType.WithdrawalRefund or TransactionType.ReferralReward or TransactionType.ClubFeeIncome => tx.Amount,
                        // RentIncome игнорируем
                        _ => 0m
                    };
                    runningEquity += deltaEquity;

                    if (tx.Type == TransactionType.RentIncome)
                    {
                        runningRent += tx.Amount;

                        if (tx.Timestamp >= periodStart && tx.Timestamp <= periodEnd)
                            totalRentForPeriod += tx.Amount;
                    }

                    assetMap[dateStr] = Math.Round(runningTotalAll, 2);
                    equityMap[dateStr] = Math.Round(runningEquity, 2);
                    rentMap[dateStr] = Math.Round(runningRent, 2);
                }

                // === 3) Значения на начало и конец месяца ===
                decimal assetsStart = 0m, assetsEnd = 0m;
                decimal equityStart = 0m, equityEnd = 0m;
                // todo test periodStart = new DateTime(2024,01,01);
                string startStr = periodStart.ToString("yyyy-MM-dd");
                string endStr = periodEnd.ToString("yyyy-MM-dd");

                foreach (var kv in assetMap)
                {
                    if (string.Compare(kv.Key, startStr, StringComparison.Ordinal) < 0)
                    {
                        assetsStart = kv.Value;
                        if (equityMap.TryGetValue(kv.Key, out var eqVal))
                            equityStart = eqVal;
                    }
                }

                foreach (var kv in assetMap)
                {
                    if (string.Compare(kv.Key, endStr, StringComparison.Ordinal) <= 0)
                    {
                        assetsEnd = kv.Value;
                        if (equityMap.TryGetValue(kv.Key, out var eqVal))
                            equityEnd = eqVal;
                    }
                }

                var totalPnl = assetsEnd - assetsStart;
                var equityPnl = equityEnd - equityStart;

                // Транзакции только за месяц
                var monthTx = allTx
                    .Where(t => t.Timestamp >= periodStart && t.Timestamp <= periodEnd)
                    .OrderBy(t => t.Timestamp)
                    .ToList();

                //расчёт сумм по типам:
                var totalDeposits = monthTx.Where(t => t.Type == TransactionType.Deposit).Sum(t => t.Amount);
                var totalWithdrawals = monthTx.Where(t => t.Type == TransactionType.Withdrawal).Sum(t => t.Amount);
                var totalInvestments = monthTx.Where(t => t.Type == TransactionType.Investment).Sum(t => t.Amount);
                var totalShareBuys = monthTx.Where(t => t.Type == TransactionType.ShareMarketBuy).Sum(t => t.Amount);
                var totalShareSells = monthTx.Where(t => t.Type == TransactionType.ShareMarketSell).Sum(t => t.Amount);
                var totalBuybacks = monthTx.Where(t => t.Type == TransactionType.Buyback).Sum(t => t.Amount);
                var totalRentIncomeOps = monthTx.Where(t => t.Type == TransactionType.RentIncome).Sum(t => t.Amount);

                // общий кэш-флоу за месяц (как двигание денег на кошельке, без переоценки активов):
                var netCashflow =
                    totalDeposits
                  + totalShareSells
                  + totalRentIncomeOps
                  - totalInvestments
                  - totalShareBuys
                  - totalWithdrawals
                  - totalBuybacks
                  + monthTx.Where(t => t.Type == TransactionType.InvestmentRefund || t.Type == TransactionType.WithdrawalRefund || t.Type == TransactionType.ReferralReward || t.Type == TransactionType.ClubFeeIncome).Sum(t => t.Amount)
                  - monthTx.Where(t => t.Type == TransactionType.CancelListingFee || t.Type == TransactionType.ShareMarketFee).Sum(t => t.Amount);

                // Holdings are read from current positions/prices, not reconstructed for the report period.
                var holdingsAsOf = DateTime.UtcNow;
                var rawHoldings = await _db.Investments
                    .Where(i => i.UserId == userId && i.Shares > 0)
                    .Include(i => i.Property)
                    .Select(i => new
                    {
                        i.PropertyId,
                        i.Shares,
                        CostPerShare = i.Shares > 0 ? (i.InvestedAmount / i.Shares) : 0m,
                        Title = i.Property.Title,
                        CurrentPps = (i.Property.BuybackPricePerShare.HasValue && i.Property.BuybackPricePerShare.Value > 0)
                            ? i.Property.BuybackPricePerShare.Value
                            : (i.Property.TotalShares > 0 ? (i.Property.Price / i.Property.TotalShares) : 0m)
                    })
                    .ToListAsync();

                var holdings = rawHoldings
                    .GroupBy(x => new { x.PropertyId, x.Title, x.CurrentPps })
                    .Select(g => new HoldingRow
                    {
                        PropertyId = g.Key.PropertyId,
                        Title = g.Key.Title ?? "",
                        Shares = g.Sum(z => z.Shares),
                        CostPps = g.Sum(z => z.CostPerShare * z.Shares) / Math.Max(1, g.Sum(z => z.Shares)),
                        CurrentPps = g.Key.CurrentPps
                    })
                    .OrderByDescending(h => h.MarketValue)
                    .ToList();

                // === 4.1 Картинки для объектов (ЗАКОММЕНТИРОВАНО, только для тестов позже) ===
                /*
                var propIds = holdings.Select(h => h.PropertyId).Distinct().ToList();

                var images = await _db.PropertyImages
                    .Where(pi => propIds.Contains(pi.PropertyId))
                    .GroupBy(pi => pi.PropertyId)
                    .Select(g => new
                    {
                        PropertyId = g.Key,
                        FirstImage = g.OrderBy(x => x.Id).FirstOrDefault()
                    })
                    .ToListAsync();

                var imageByProperty = new Dictionary<Guid, byte[]>();
                foreach (var x in images)
                {
                    var img = x.FirstImage;
                    if (img == null)
                        continue;

                    if (string.IsNullOrWhiteSpace(img.Base64Data))
                        continue;

                    var bytes = SafeDecodeBase64(img.Base64Data);
                    if (bytes != null)
                        imageByProperty[x.PropertyId] = bytes;
                }
                */

                // === 5) Генерим PDF (пока БЕЗ картинок) ===
                var pdfBytes = GeneratePdfReport(
                        user,
                        periodStart,
                        periodEnd,
                        holdingsAsOf,
                        assetsStart,
                        assetsEnd,
                        equityStart,
                        equityEnd,
                        totalRentForPeriod,
                        totalPnl,
                        equityPnl,
                        monthTx,
                        holdings,
                        totalDeposits,
                        totalWithdrawals,
                        totalInvestments,
                        totalShareBuys,
                        totalShareSells,
                        totalBuybacks,
                        totalRentIncomeOps,
                        netCashflow
                );

                var snapshot = await _db.InvestorMonthlyReports.AsNoTracking()
                    .Where(x => x.UserId == userId).OrderByDescending(x => x.GeneratedAt).FirstOrDefaultAsync();
                var snapshotNote = snapshot is null ? "" :
                    $"<p>Saved capital snapshot for {snapshot.ReportMonth:yyyy-MM}: captured {snapshot.GeneratedAt:yyyy-MM-dd HH:mm} UTC; capital {snapshot.TotalCapital:0.00} USD, wallet {snapshot.WalletBalance:0.00} USD, investments {snapshot.InvestmentValue:0.00} USD.</p><p>" +
                    CapitalSnapshotMath.Commentary(await _db.InvestorMonthlyReports.AnyAsync(x => x.UserId == userId && x.GeneratedAt < snapshot.GeneratedAt), false) + "</p>";
                var title = $"Monthly report {periodStart:yyyy-MM}";

                string Commentary() => $"Recorded net account cash movements (including rent): {totalPnl.ToString("0.00", CultureInfo.InvariantCulture)} USD. " +
                    $"Recorded rental receipts: {totalRentForPeriod.ToString("0.00", CultureInfo.InvariantCulture)} USD.";
                var commentary = _commentaryCache is null ? Commentary() :
                    _commentaryCache.GetOrCreate(("monthly-report-commentary-v1", userId, periodStart, totalPnl, totalRentForPeriod), entry =>
                    {
                        entry.AbsoluteExpirationRelativeToNow = TimeSpan.FromMinutes(30);
                        return Commentary();
                    });
                var periodKey = periodStart.ToString("yyyy-MM");
                var claim = await ClaimEmailSubmissionAsync(userId, periodKey);
                if (!claim.ShouldSend) return true;
                pendingSubmissionId = claim.Id;
                var submitted = await _email.SendEmailWithAttachmentAsync(
                    user.Email,
                    title,
                    $"<p>Hello, {System.Net.WebUtility.HtmlEncode(user.FullName)}!</p>" +
                    $"<p>We attached your report for period {periodStart:yyyy-MM}.</p><p>{commentary}</p>{snapshotNote}",
                    $"monthly-report-{periodStart:yyyy-MM}.pdf",
                    pdfBytes
                );
                await SetEmailSubmissionStatusAsync(claim.Id, submitted ? EmailSubmitted : EmailFailed);
                return submitted;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Monthly report failed for user {UserId}", userId);
                try
                {
                    _db.ActionLogs.Add(new ActionLog
                    {
                        UserId = new Guid("2273adeb-483c-4104-a3a9-585b3dad9e27"), // todo check
                        Action = "GenerateAndSendMonthlyReportAsync error",
                        Details = ex.Message,
                    });
                    await _db.SaveChangesAsync();
                }
                catch (Exception logException)
                {
                    _logger.LogError(logException, "Unable to persist monthly report failure for user {UserId}", userId);
                }

                // A durable Pending claim means SMTP may already have accepted the email.
                // Suppress automatic retry in that ambiguous window to avoid a duplicate.
                return pendingSubmissionId.HasValue;
            }
        }

        private async Task<EmailSubmissionClaim> ClaimEmailSubmissionAsync(Guid userId, string periodKey)
        {
            await using var transaction = await _db.Database.BeginTransactionAsync();
            var lockKey = $"monthly-report-email:{userId:D}:{periodKey}";
            await _db.Database.ExecuteSqlInterpolatedAsync($"SELECT pg_advisory_xact_lock(hashtext({lockKey}))");

            var existing = await _db.ActionLogs.AsNoTracking()
                .Where(x => x.UserId == userId && x.Details == periodKey &&
                    (x.Action == EmailPending || x.Action == EmailSubmitted || x.Action == EmailFailed))
                .OrderByDescending(x => x.Timestamp)
                .ToListAsync();

            var submitted = existing.FirstOrDefault(x => x.Action == EmailSubmitted);
            if (submitted is not null)
            {
                await transaction.CommitAsync();
                return new EmailSubmissionClaim(submitted.Id, false);
            }

            var pending = existing.FirstOrDefault(x => x.Action == EmailPending);
            if (pending is not null)
            {
                _logger.LogWarning("Monthly report email outcome is pending review for user {UserId}, period {Period}", userId, periodKey);
                await transaction.CommitAsync();
                return new EmailSubmissionClaim(pending.Id, false);
            }

            var failed = existing.FirstOrDefault(x => x.Action == EmailFailed);
            var id = failed?.Id ?? Guid.NewGuid();
            if (failed is null)
            {
                var now = DateTime.UtcNow;
                await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    INSERT INTO ""ActionLogs"" (""Id"", ""UserId"", ""Action"", ""Details"", ""Timestamp"")
                    VALUES ({id}, {userId}, {EmailPending}, {periodKey}, {now})");
            }
            else
            {
                var now = DateTime.UtcNow;
                await _db.Database.ExecuteSqlInterpolatedAsync($@"
                    UPDATE ""ActionLogs""
                    SET ""Action"" = {EmailPending}, ""Timestamp"" = {now}
                    WHERE ""Id"" = {id} AND ""Action"" = {EmailFailed}");
            }

            await transaction.CommitAsync();
            return new EmailSubmissionClaim(id, true);
        }

        private async Task SetEmailSubmissionStatusAsync(Guid id, string status)
        {
            var now = DateTime.UtcNow;
            var rows = await _db.Database.ExecuteSqlInterpolatedAsync($@"
                UPDATE ""ActionLogs""
                SET ""Action"" = {status}, ""Timestamp"" = {now}
                WHERE ""Id"" = {id} AND ""Action"" = {EmailPending}");
            if (rows != 1)
                throw new InvalidOperationException("Monthly report email claim was no longer pending.");
        }

        // === PDF генерация через QuestPDF ===
        private byte[] GeneratePdfReport(
                      User user,
                      DateTime from,
                      DateTime to,
                      DateTime holdingsAsOf,
                      decimal assetsStart,
                      decimal assetsEnd,
                      decimal equityStart,
                      decimal equityEnd,
                      decimal rentForPeriod,
                      decimal totalPnl,
                      decimal equityPnl,
                      List<UserTransaction> txs,
                      List<HoldingRow> holdings,
                      decimal totalDeposits,
                      decimal totalWithdrawals,
                      decimal totalInvestments,
                      decimal totalShareBuys,
                      decimal totalShareSells,
                      decimal totalBuybacks,
                      decimal totalRentIncomeOps,
                      decimal netCashflow
                  )
        {
            var culture = System.Globalization.CultureInfo.InvariantCulture;

            var doc = Document.Create(container =>
            {
                container.Page(page =>
                {
                    page.Margin(30);
                    page.Size(PageSizes.A4);

                    page.Header().Row(row =>
                    {
                        row.RelativeItem().Column(col =>
                        {
                            col.Item().Text($"Monthly report {from:yyyy-MM}")
                                .FontSize(20).SemiBold();
                            col.Item().Text($"User: {user.FullName} ({user.Email})")
                                .FontSize(10);
                            col.Item().Text($"Period: {from:yyyy-MM-dd} – {to:yyyy-MM-dd}")
                                .FontSize(10);
                        });
                    });

                    page.Content().Column(col =>
                    {


                        col.Item()
                            .ShowOnce()
                            .AlignRight()
                            .Text(t =>
                            {
                                t.Span("This report consists of ").FontSize(9);
                                t.TotalPages().FontSize(9).SemiBold();
                                t.Span(" pages.").FontSize(9).FontColor(Colors.Grey.Darken2);
                            });


                        // Summary
                        col.Item().PaddingBottom(10).Column(summary =>
                        {
                            summary.Item().Text("Summary").FontSize(14).SemiBold().Underline();

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Cumulative net recorded cash movements before period: ").SemiBold().FontSize(10);
                                txt.Span($"{assetsStart.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Cumulative net recorded cash movements through period end: ").SemiBold().FontSize(10);
                                txt.Span($"{assetsEnd.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Net recorded cash movements this period (including rent): ").SemiBold().FontSize(10)
                                   .FontColor(totalPnl >= 0 ? Colors.Green.Darken2 : Colors.Red.Darken2);
                                txt.Span($"{totalPnl.ToString("F2", culture)} USD").FontSize(10)
                                   .FontColor(totalPnl >= 0 ? Colors.Green.Darken2 : Colors.Red.Darken2);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Net recorded cash movements this period (excluding rent): ").SemiBold().FontSize(10)
                                   .FontColor(equityPnl >= 0 ? Colors.Green.Darken2 : Colors.Red.Darken2);
                                txt.Span($"{equityPnl.ToString("F2", culture)} USD").FontSize(10)
                                   .FontColor(equityPnl >= 0 ? Colors.Green.Darken2 : Colors.Red.Darken2);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Rent income this month: ").SemiBold().FontSize(10);
                                txt.Span($"{rentForPeriod.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text("Transaction movement totals are not portfolio valuations or investment profit.")
                                .FontSize(9).Italic().FontColor(Colors.Grey.Darken2);


                            // операции

                            summary.Item().Text("Operations this month").FontSize(12).SemiBold().Underline();

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Deposits: ").SemiBold().FontSize(10);
                                txt.Span($"{totalDeposits.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Withdrawals: ").SemiBold().FontSize(10);
                                txt.Span($"{totalWithdrawals.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Investments (primary): ").SemiBold().FontSize(10);
                                txt.Span($"{totalInvestments.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Share market BUY: ").SemiBold().FontSize(10);
                                txt.Span($"{totalShareBuys.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Share market SELL: ").SemiBold().FontSize(10);
                                txt.Span($"{totalShareSells.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Buyback operations: ").SemiBold().FontSize(10);
                                txt.Span($"{totalBuybacks.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Rent income (transactions): ").SemiBold().FontSize(10);
                                txt.Span($"{totalRentIncomeOps.ToString("F2", culture)} USD").FontSize(10);
                            });

                            summary.Item().Text(txt =>
                            {
                                txt.Span("Net cashflow this month: ").SemiBold().FontSize(10)
                                   .FontColor(netCashflow >= 0 ? Colors.Green.Darken2 : Colors.Red.Darken2);
                                txt.Span($"{netCashflow.ToString("F2", culture)} USD").FontSize(10)
                                   .FontColor(netCashflow >= 0 ? Colors.Green.Darken2 : Colors.Red.Darken2);
                            });
                        });

                        // Holdings (портфель без картинок)
                        col.Item().PaddingBottom(10).Column(hold =>
                        {
                            hold.Item().Text($"Current holdings as of {holdingsAsOf:yyyy-MM-dd HH:mm} UTC")
                                .FontSize(14).SemiBold().Underline();
                            hold.Item().Text("Current saved property prices are used; these are not historical period-end positions.")
                                .FontSize(9).Italic().FontColor(Colors.Grey.Darken2);

                            if (holdings.Count == 0)
                            {
                                hold.Item().Text("No active holdings").FontSize(10).Italic();
                                return;
                            }

                            hold.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    // БЕЗ Photo:
                                    cols.RelativeColumn(3);    // Property
                                    cols.ConstantColumn(60);   // Shares
                                    cols.ConstantColumn(70);   // Cost/Share
                                    cols.ConstantColumn(70);   // Current price/share
                                    cols.ConstantColumn(80);   // Value
                                    cols.ConstantColumn(70);   // Value change vs. cost
                                });

                                table.Header(header =>
                                {
                                    header.Cell().Element(HCell).Text("Property");
                                    header.Cell().Element(HCell).AlignRight().Text("Shares");
                                    header.Cell().Element(HCell).AlignRight().Text("Cost/Share");
                                    header.Cell().Element(HCell).AlignRight().Text("Current price/share");
                                    header.Cell().Element(HCell).AlignRight().Text("Value");
                                    header.Cell().Element(HCell).AlignRight().Text("Value change vs. cost");

                                    static IContainer HCell(IContainer c) =>
                                        c.DefaultTextStyle(t => t.SemiBold())
                                         .Padding(3)
                                         .Background(Colors.Grey.Lighten3)
                                         .Border(0.5f)
                                         .BorderColor(Colors.Grey.Darken2);
                                });

                                foreach (var h in holdings)
                                {
                                    table.Cell().Element(BCell).Text(h.Title);
                                    table.Cell().Element(BCell).AlignRight().Text(h.Shares.ToString());
                                    table.Cell().Element(BCell).AlignRight().Text(h.CostPps.ToString("F2", culture));
                                    table.Cell().Element(BCell).AlignRight().Text(h.CurrentPps.ToString("F2", culture));
                                    table.Cell().Element(BCell).AlignRight().Text(h.MarketValue.ToString("F2", culture));

                                    var pnlColor = h.Gain >= 0 ? Colors.Green.Darken2 : Colors.Red.Darken2;
                                    table.Cell().Element(BCell).AlignRight()
                                         .Text(h.Gain.ToString("F2", culture))
                                         .FontColor(pnlColor);

                                    static IContainer BCell(IContainer c) =>
                                        c.Padding(3)
                                         .BorderBottom(0.25f)
                                         .BorderColor(Colors.Grey.Lighten2);
                                }
                            });
                        });

                        // --- Закомментированный вариант с колонкой Photo для будущих тестов ---
                        /*
                        col.Item().PaddingBottom(10).Column(holdWithImages =>
                        {
                            holdWithImages.Item().Text("Holdings (with photos)").FontSize(14).SemiBold().Underline();

                            holdWithImages.Item().Table(table =>
                            {
                                table.ColumnsDefinition(cols =>
                                {
                                    cols.ConstantColumn(60);   // Photo
                                    cols.RelativeColumn(3);    // Property
                                    cols.ConstantColumn(60);   // Shares
                                    cols.ConstantColumn(70);   // Cost/Share
                                    cols.ConstantColumn(70);   // Price/Share
                                    cols.ConstantColumn(80);   // Value
                                    cols.ConstantColumn(70);   // P&L
                                });

                                // header + rows см. старую реализацию с imageByProperty
                            });
                        });
                        */

                        // Переводим на новую страницу перед транзакциями
                        col.Item().PageBreak();

                        // Таблица транзакций
                        col.Item().PaddingBottom(5).Text("Transactions this month")
                            .FontSize(14)
                            .SemiBold()
                            .Underline();

                        col.Item().Table(table =>
                        {
                            table.ColumnsDefinition(cols =>
                            {
                                cols.ConstantColumn(70);  // Date
                                cols.ConstantColumn(50);  // Type
                                cols.RelativeColumn(1);   // Property
                                cols.ConstantColumn(70);  // Amount
                                cols.ConstantColumn(40);  // Shares
                                cols.RelativeColumn(1.8f);   // Notes
                            });

                            table.Header(header =>
                            {
                                header.Cell().Element(CellHeader).Text("Date");
                                header.Cell().Element(CellHeader).Text("Type");
                                header.Cell().Element(CellHeader).Text("Property");
                                header.Cell().Element(CellHeader).Text("Amount");
                                header.Cell().Element(CellHeader).Text("Shares");
                                header.Cell().Element(CellHeader).Text("Notes");

                                static IContainer CellHeader(IContainer container) =>
                                    container.DefaultTextStyle(t => t.SemiBold())
                                             .Padding(2)
                                             .Background(Colors.Grey.Lighten3)
                                             .Border(0.5f)
                                             .BorderColor(Colors.Grey.Darken2);
                            });

                            foreach (var t in txs)
                            {
                                table.Cell().Element(CellBody).Text(t.Timestamp.ToString("yyyy-MM-dd"));
                                table.Cell().Element(CellBody)
                                        //  .AlignCenter()  
                                        .Text(ShortenType(t.Type));
                                //table.Cell().Element(CellBody).Text(t.Type.ToString());
                                table.Cell().Element(CellBody).Text(t.PropertyTitle ?? "");

                                var amountText = FormatAmount(t.Type, t.Amount, culture);
                                var amountColor = GetAmountColor(t.Type);
                                //table.Cell().Element(CellBody).AlignRight().Text(amountText);
                                table.Cell().Element(CellBody).AlignRight().Text(amountText).FontColor(amountColor);
                                //table.Cell().Element(CellBody).AlignRight().Text(t.Amount.ToString("F2", culture));

                                table.Cell().Element(CellBody).AlignRight().Text(t.Shares?.ToString() ?? "");
                                table.Cell().Element(CellBody).Text(t.Notes ?? "");

                                static IContainer CellBody(IContainer container) =>
                                    container.Padding(2)
                                             .BorderBottom(0.25f)
                                             .BorderColor(Colors.Grey.Lighten2);
                            }
                        });
                    });

                    //page.Footer().AlignRight().Text(x =>
                    //{
                    //    x.Span("Generated at ").FontSize(8);
                    //    x.Span($"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC").FontSize(8).Italic();


                    //});

                    page.Footer().Row(row =>
                    {
                        // слева — время генерации
                        row.RelativeItem().AlignLeft().Text(x =>
                        {
                            x.Span("Generated at ").FontSize(8);
                            x.Span($"{DateTime.UtcNow:yyyy-MM-dd HH:mm} UTC")
                             .FontSize(8)
                             .Italic();
                        });

                        // справа — "Page X / Y"
                        row.ConstantItem(120).AlignRight().Text(t =>
                        {
                            t.Span("Page ").FontSize(8);
                            t.CurrentPageNumber().FontSize(8);
                            t.Span(" / ").FontSize(8);
                            t.TotalPages().FontSize(8);
                        });
                    });



                });
            });

            return doc.GeneratePdf();
        }

        // 4 символа + многоточие
        private static string ShortenType(TransactionType type)
        {
            var s = type.ToString();
            if (string.IsNullOrEmpty(s))
                return string.Empty;


            return s.Length <= 4 ? s : s.Substring(0, 4) + "…";
        }

        // какие типы считаем "оттоком" (деньги уходят с кошелька)
        private static bool IsOutflow(TransactionType type)
        {
            switch (type)
            {
                case TransactionType.Withdrawal:
                case TransactionType.Investment:
                case TransactionType.ShareMarketBuy:
                case TransactionType.Buyback:
                case TransactionType.ReferralCodePurchase:
                case TransactionType.CancelListingFee:
                case TransactionType.ShareMarketFee:
                    return true;

                default:
                    return false;
            }
        }

        // формат суммы для колонки AMOUNT
        private static string FormatAmount(TransactionType type, decimal amount, IFormatProvider culture)
        {
            var abs = Math.Abs(amount);

            if (IsOutflow(type))
            {
                return $"(-{abs.ToString("F2", culture)})";
            }

            return abs.ToString("F2", culture);
        }

        private static string GetAmountColor(TransactionType type)
        {
            return IsOutflow(type) ? Colors.Red.Darken2 : Colors.Green.Darken2;
        }


        // служебная модель для «витрины активов»
        class HoldingRow
        {
            public Guid PropertyId { get; set; }
            public string Title { get; set; } = "";
            public int Shares { get; set; }
            public decimal CostPps { get; set; }
            public decimal CurrentPps { get; set; }
            public decimal MarketValue => Math.Round(CurrentPps * Shares, 2);
            public decimal Gain => Math.Round((CurrentPps - CostPps) * Shares, 2);
        }

        // безопасная декодировка base64 (с обрезкой data: префикса и ограничением размера)
        // сейчас НЕ используется, но оставляем для будущего, если вернём картинки
        static byte[]? SafeDecodeBase64(string base64)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(base64))
                    return null;

                var i = base64.IndexOf("base64,", StringComparison.OrdinalIgnoreCase);
                var pure = i >= 0 ? base64[(i + "base64,".Length)..] : base64;

                const int maxBase64Length = 700_000;
                if (pure.Length > maxBase64Length)
                    return null;

                return Convert.FromBase64String(pure);
            }
            catch
            {
                return null;
            }
        }
    }
}
