export type ClubLevel = 'Explorer' | 'Expert' | 'Visionary' | 'VIP';

export function clubLevel(value: unknown): ClubLevel | null {
  return value === 'Explorer' || value === 'Expert' || value === 'Visionary' || value === 'VIP' ? value : null;
}

export function financialDisplay(input: {
  reserveComplete?: boolean; status?: unknown; fee?: unknown; historyComplete?: boolean;
  historyAvailable: boolean; historyRequestFailed?: boolean; demo: boolean; clubRequestFailed: boolean;
}) {
  const status = input.reserveComplete === true ? clubLevel(input.status) : null;
  const fee = status && typeof input.fee === 'number' && Number.isFinite(input.fee) &&
    input.fee >= 0 && input.fee <= 1 ? input.fee : null;
  return {
    status, fee, assetsComplete: input.reserveComplete === true,
    clubState: status ? 'ready' : input.reserveComplete === false ? 'incomplete' :
      input.clubRequestFailed ? 'error' : 'unavailable',
    historyState: !input.historyAvailable ? (input.historyRequestFailed ? 'error' : 'unavailable') :
      input.historyComplete === false || (input.demo && input.historyComplete !== true) ? 'incomplete' : 'ready',
  } as const;
}

export function homeCopy(russian: boolean) {
  return russian ? {
    unknown: 'Статус недоступен', incomplete: 'Данные активов неполны', history: 'История неполна',
    error: 'Не удалось загрузить данные', historyUnavailable: 'Нет данных истории', fee: 'Текущая комиссия', unavailable: 'Нет данных',
  } : {
    unknown: 'Status unavailable', incomplete: 'Asset data is incomplete', history: 'History is incomplete',
    error: 'Unable to load data', historyUnavailable: 'No history data available', fee: 'Current fee', unavailable: 'No data available',
  };
}

export function isRussianLocale(locale: string | undefined) {
  return /^ru(?:-|_|$)/i.test(locale ?? '');
}
