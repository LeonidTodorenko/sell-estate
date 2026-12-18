import { financeCompleteness, financeHistorySummary, usableFinanceHistory } from '../src/services/financeHistory';

test('requires explicit Demo completeness and preserves independently complete history', () => {
  expect(financeCompleteness({ demo: true })).toEqual({ history: false, assets: false });
  expect(financeCompleteness({ demo: true, historyComplete: true, reserveComplete: false }))
    .toEqual({ history: true, assets: false });
  expect(financeCompleteness({ historyComplete: false, reserveComplete: true }))
    .toEqual({ history: false, assets: true });
  expect(financeCompleteness({ historyComplete: true, reserveComplete: true }))
    .toEqual({ history: true, assets: true });
});

test('unknown history never becomes zero or a partial series', () => {
  const points = [{ date: '2026-02-01', total: 20 }, { date: '2026-01-01', total: 0 }];
  expect(usableFinanceHistory(points, false)).toBeNull();
  expect(usableFinanceHistory([...points, { date: 'bad', total: 1 }], true)).toBeNull();
  expect(usableFinanceHistory([{ date: '2026-01-01', total: NaN }], true)).toBeNull();
  expect(usableFinanceHistory(undefined, true)).toBeNull();
  expect(usableFinanceHistory(points, true)?.map(p => p.total)).toEqual([0, 20]);
  expect(financeHistorySummary([])).toEqual({ currentValue: null, deltaValue: null, deltaPercent: null });
  expect(financeHistorySummary([{ date: '2026-01-01', total: 0 }]))
    .toEqual({ currentValue: 0, deltaValue: null, deltaPercent: null });
  expect(financeHistorySummary([{ date: '2026-01-01', total: 10 }, { date: '2026-02-01', total: 15 }]))
    .toEqual({ currentValue: 15, deltaValue: 5, deltaPercent: 50 });
});
