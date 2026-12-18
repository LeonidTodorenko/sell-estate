export interface FinanceHistoryPoint {
  date: string;
  total: number;
}

// Reject the entire series if any point is invalid. A missing point can change the trend.
export function usableFinanceHistory(points: FinanceHistoryPoint[] | undefined, complete: boolean): FinanceHistoryPoint[] | null {
  if (!complete || !Array.isArray(points) || points.some(p =>
    !p || typeof p.total !== 'number' || !Number.isFinite(p.total) ||
    typeof p.date !== 'string' || !Number.isFinite(Date.parse(p.date)))) return null;
  return points.slice().sort((a, b) => Date.parse(a.date) - Date.parse(b.date));
}

export function financeHistorySummary(points: FinanceHistoryPoint[]) {
  if (!points.length) return { currentValue: null, deltaValue: null, deltaPercent: null };
  const first = points[0].total;
  const last = points[points.length - 1].total;
  if (points.length === 1) return { currentValue: last, deltaValue: null, deltaPercent: null };
  const deltaValue = last - first;
  return { currentValue: last, deltaValue, deltaPercent: first > 0 ? deltaValue / first * 100 : null };
}

export function financeCompleteness(data: { historyComplete?: boolean; reserveComplete?: boolean; demo?: boolean }) {
  return {
    history: data.historyComplete !== false && (!data.demo || data.historyComplete === true),
    assets: data.reserveComplete !== false && (!data.demo || data.reserveComplete === true),
  };
}
