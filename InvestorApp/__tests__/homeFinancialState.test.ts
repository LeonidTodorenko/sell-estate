import { clubLevel, financialDisplay, homeCopy, isRussianLocale } from '../src/services/homeFinancialState';

const base = { reserveComplete: true, status: 'Expert', fee: .09, historyComplete: true,
  historyAvailable: true, demo: true, clubRequestFailed: false };
test.each(['Explorer', 'Expert', 'Visionary', 'VIP'])('recognizes %s', status => {
  expect(clubLevel(status)).toBe(status);
  expect(financialDisplay({ ...base, status }).status).toBe(status);
});
test('unknown status and unverified fees are never presented as Explorer', () => {
  expect(clubLevel('Unknown')).toBeNull();
  expect(financialDisplay({ ...base, status: null }).fee).toBeNull();
  expect(financialDisplay({ ...base, reserveComplete: false }).status).toBeNull();
  expect(financialDisplay({ ...base, reserveComplete: false }).fee).toBeNull();
  expect(financialDisplay({ ...base, fee: NaN }).fee).toBeNull();
});
test('distinguishes incomplete history, unavailable data and API failure', () => {
  expect(financialDisplay({ ...base, historyComplete: false }).historyState).toBe('incomplete');
  expect(financialDisplay({ ...base, historyComplete: undefined }).historyState).toBe('incomplete');
  expect(financialDisplay({ ...base, historyAvailable: false }).historyState).toBe('unavailable');
  expect(financialDisplay({ ...base, historyAvailable: false, historyRequestFailed: true }).historyState).toBe('error');
  expect(financialDisplay({ ...base, reserveComplete: false }).clubState).toBe('incomplete');
  expect(financialDisplay({ ...base, reserveComplete: undefined, clubRequestFailed: true }).clubState).toBe('error');
});
test('financial messages support Russian and English', () => {
  expect(isRussianLocale('ru-RU')).toBe(true);
  expect(isRussianLocale('en-US')).toBe(false);
  expect(homeCopy(true).history).toBe('История неполна');
  expect(homeCopy(false).history).toBe('History is incomplete');
});
