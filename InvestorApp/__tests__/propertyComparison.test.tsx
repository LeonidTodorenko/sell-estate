import React from 'react';
import { Buffer } from 'buffer';
import { act, create, type ReactTestRenderer } from 'react-test-renderer';
import { AuthContext } from '../src/contexts/AuthContext';
import api from '../src/api';
import PropertyComparisonScreen from '../src/screens/PropertyComparisonScreen';
import { rentalAmounts } from '../src/components/PropertyComparisonCharts';
import { useAssistant } from '../src/screens/useAssistant';

jest.mock('../src/api', () => ({ __esModule: true, default: { get: jest.fn() } }));
jest.mock('../src/contexts/AuthContext', () => ({ AuthContext: require('react').createContext({}) }));

const marina = '11111111-1111-1111-1111-111111111111';
const downtown = '22222222-2222-2222-2222-222222222222';
const titleA = 'Marina Rental Residence';
const titleB = 'Downtown Residence';
const catalog = [
  { id: marina, title: titleA, totalShares: 100, imageBase64: 'data:image/jpeg;base64,fixture', status: 'rented' },
  { id: downtown, title: titleB, totalShares: 100, status: 'available' },
];

function item(index: number, shares: number, demo: boolean, assumePeriodStart: boolean) {
  const second = index === 1;
  return {
    ...catalog[index], canApply: second, purchasableShares: second ? (demo ? 100 : 20) : 0,
    rateSource: second ? null : 'Committee fixture', ratesAsOf: '2026-12-24',
    forecast: {
      recordedPropertyPrice: second ? null : 120000, offerPricePerShare: second ? 900 : 1000,
      rentalStartSource: second ? (assumePeriodStart ? 'forecast-period-start' : null) : 'confirmed',
      rentAssumptions: { startDate: !second || assumePeriodStart ? '2026-12-24' : null },
      rentalFeeSource: demo ? 'demo' : 'current', currentRentalFeePercent: demo ? 0 : 9,
      scenarios: second ? [] : ['base', 'optimistic', 'negative'].map((id, i) => ({
        id, annualGrowthPercent: [2, 6, -10][i],
        points: Array.from({ length: 11 }, (_, year) => ({
          year, positionValue: 1000 * shares + (i + 1) * 100 * year,
          unrealizedChangeFromRecordedValue: (i + 1) * 100 * year,
        })),
      })),
      rentalProjection: { missingInputs: second && !assumePeriodStart ? ['rentStartDate'] : [],
        points: Array.from({ length: 11 }, (_, year) => ({
          year, beforeClubFee: shares * year * 120, afterClubFee: shares * year * (demo ? 120 : 109.2),
        })) },
    },
  };
}

function jwt(id: string, demo: boolean) {
  const payload = Buffer.from(JSON.stringify({ sub: id, isDemo: demo })).toString('base64');
  return 'header.' + payload + '.signature';
}

test('property comparison handles selection, pictures, missing inputs, local horizons, shares, stress and Normal/Demo scope', async () => {
  jest.useFakeTimers();
  const calls = api.get as jest.Mock;
  calls.mockImplementation((path, config) => {
    if (path === '/properties') return Promise.resolve({ data: catalog });
    if (path.endsWith('/images')) return Promise.resolve({ data: [{ base64Data: 'data:image/jpeg;base64,fixture2' }] });
    const { shares, assumePeriodStart, first, second } = config.params;
    const demo = config.investmentDemo;
    const items = [item(0, shares, demo, assumePeriodStart), item(1, shares, demo, assumePeriodStart)];
    return Promise.resolve({ data: { demo, shares, items: [items.find(p => p.id === first), items.find(p => p.id === second)] } });
  });
  let tree!: ReactTestRenderer;
  const normal = '33333333-3333-3333-3333-333333333333';
  const demoOwner = '44444444-4444-4444-4444-444444444444';
  const screen = (id: string, demo: boolean, preselect = false) => <AuthContext.Provider
    value={{ session: { accessToken: jwt(id, demo) } } as React.ContextType<typeof AuthContext>}>
    <PropertyComparisonScreen {...({ route: { params: { first: marina, second: preselect ? downtown : undefined } }, navigation: {} } as any)}/>
  </AuthContext.Provider>;
  const labels = () => JSON.stringify(tree.toJSON());
  const press = async (label: string) => {
    const button = tree.root.findAll(node => node.props.accessibilityRole === 'button' && typeof node.props.onPress === 'function')
      .find(node => node.props.accessibilityLabel === label || node.findAll(n => typeof n.props.children === 'string' && n.props.children === label).length > 0);
    expect(button).toBeDefined();
    await act(async () => button!.props.onPress());
  };
  const flush = async () => { await act(async () => { jest.advanceTimersByTime(350); }); };
  try {
    await act(async () => { tree = create(screen(normal, false)); });
    await press('Choose second property');
    await press(titleB);
    await flush();
    expect(calls).toHaveBeenCalledWith('/investment-planner/comparison', expect.objectContaining({
      params: { first: marina, second: downtown, shares: 1, assumePeriodStart: false }, investmentOwner: normal, investmentDemo: false,
    }));
    expect(labels()).toContain('Purchase closed');
    expect(labels()).toContain('20 available to purchase');
    expect(labels()).toContain('Unavailable');
    expect(labels()).toContain('$120,000.00');
    expect(labels()).toContain('Marina Rental Residence photo');
    expect(labels()).toContain('Downtown Residence photo');
    expect(labels()).toContain('Cumulative modeled rent');
    expect(labels()).not.toContain('Stress position values');
    const beforeHorizon = calls.mock.calls.filter(([p]) => p === '/investment-planner/comparison').length;
    await press('7 years');
    expect(labels()).toContain('Year 7');
    expect(calls.mock.calls.filter(([p]) => p === '/investment-planner/comparison')).toHaveLength(beforeHorizon);
    await press('Value chart year 3');
    expect(labels()).toContain('Selected year · 3');
    await press('Risk · stress scenario');
    expect(labels()).toContain('Stress position values');
    await act(async () => tree.root.findAll(n => n.props.accessibilityLabel === 'Shares per property' && typeof n.props.onChangeText === 'function')[0].props.onChangeText('4'));
    await flush();
    expect(calls).toHaveBeenCalledWith('/investment-planner/comparison', expect.objectContaining({
      params: { first: marina, second: downtown, shares: 4, assumePeriodStart: false },
    }));
    await act(async () => tree.root.findAll(n => n.props.accessibilityLabel === 'Assume rent starts at forecast start' && typeof n.props.onValueChange === 'function')[0].props.onValueChange(true));
    await flush();
    expect(labels()).toContain('Conditional rent start');
    expect(labels()).toContain('Current rental fee');
    await act(async () => tree.update(screen(demoOwner, true, true)));
    await flush();
    expect(labels()).toContain('Demo rental fee');
    expect(labels()).not.toContain('Current rental fee');
    expect(labels()).toContain('100 available to purchase');
    expect(calls).toHaveBeenCalledWith('/investment-planner/comparison', expect.objectContaining({
      investmentOwner: demoOwner, investmentDemo: true, params: { first: marina, second: downtown, shares: 1, assumePeriodStart: false },
    }));
  } finally {
    if (tree) await act(async () => tree.unmount());
    jest.useRealTimers();
  }
});

test('rental amounts preserve unknown fee and known gross rent independently', () => {
  const value = item(0, 1, false, false);
  value.forecast.rentalProjection.missingInputs = ['rentFeePercent'];
  expect(rentalAmounts(value, 5)).toEqual({ before: 600, after: null });
});

test('assistant delivers validated property IDs for direct comparison navigation', async () => {
  const fetchMock = jest.spyOn(global, 'fetch').mockResolvedValue({
    ok: true, json: async () => ({ status: 'answered', topic: 'investment-comparison',
      answer: 'Сравнение', language: 'ru', comparisonPropertyIds: [marina, downtown] }),
  } as Response);
  let hook!: ReturnType<typeof useAssistant>;
  let tree!: ReactTestRenderer;
  function Harness() {
    hook = useAssistant('http://127.0.0.1/api', 'fixture-token');
    return null;
  }
  try {
    await act(async () => { tree = create(<Harness/>); });
    await act(async () => hook.send('Сравни Marina Rental Residence и Downtown Residence'));
    expect(hook.messages[0].comparisonPropertyIds).toEqual([marina, downtown]);
    expect(hook.copy.send).toBe('Send');
  } finally {
    fetchMock.mockRestore();
    if (tree) await act(async () => tree.unmount());
  }
});


test('guest comparison requests no private forecast and offers sign-in', async () => {
  const calls = api.get as jest.Mock;
  calls.mockClear();
  let tree!: ReactTestRenderer;
  const navigation = { navigate: jest.fn() };
  await act(async () => { tree = create(<AuthContext.Provider value={{ session: null } as React.ContextType<typeof AuthContext>}>
    <PropertyComparisonScreen {...({ route: { params: { first: marina, second: downtown } }, navigation } as any)}/>
  </AuthContext.Provider>); });
  expect(JSON.stringify(tree.toJSON())).toContain('Sign in to compare properties');
  expect(calls).not.toHaveBeenCalled();
  await act(async () => tree.unmount());
});
