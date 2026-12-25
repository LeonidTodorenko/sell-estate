import React from 'react';
import { Text, TextInput } from 'react-native';
import { act, create, type ReactTestRenderer } from 'react-test-renderer';
import api from '../src/api';
import InvestmentPlanner from '../src/components/InvestmentPlanner';

jest.mock('../src/api', () => ({ __esModule: true, default: { post: jest.fn() } }));
jest.mock('../src/components/AssistantScenarioCard', () => ({
  readScenario: (card: any) => card,
  ScenarioPlot: () => null,
}));

const forecast = (ownedShares = 0) => ({
  schemaVersion: 1, currency: 'USD', shares: 1, asOf: '2026-12-24', ownedShares,
  recordedPropertyPrice: 1000000, offerPricePerShare: 1100, primaryPurchaseCost: 1100,
  currentRentalFeePercent: 8, rentalStartSource: 'forecast-period-start',
  rentAssumptions: { startDate: '2026-12-24', feePercent: 8 },
  scenarios: [['negative', -10], ['base', 6], ['optimistic', 10]].map(([id, rate]) => ({
    id, annualGrowthPercent: rate, points: [0, 1, 3, 5, 10].map(year => ({ year, positionValue: 1000 })),
  })),
  rentalProjection: { points: [0, 1, 3, 5, 10].map(year => ({ year, beforeClubFee: 100, afterClubFee: 92 })) },
});
const response = (owned = 0) => ({ data: { demo: false, canApply: false, cost: 1100, forecast: forecast(owned), rateSource: 'Approved' } });
const tick = async () => { await act(async () => { jest.advanceTimersByTime(400); }); };
const button = (tree: ReactTestRenderer, label: string) => tree.root.findAll(n =>
  typeof n.props.onPress === 'function' && (n.props.accessibilityLabel === label ||
    (typeof n.props.children === 'object' && n.props.children?.props?.children?.includes?.(label))))[0];

beforeEach(() => { jest.useFakeTimers(); (api.post as jest.Mock).mockReset(); });
afterEach(() => { jest.useRealTimers(); });

test('automatically calculates, initializes holdings, and debounces period and share changes', async () => {
  (api.post as jest.Mock).mockResolvedValue(response(2));
  let tree!: ReactTestRenderer;
  await act(async () => { tree = create(<InvestmentPlanner propertyId="marina" name="Marina" totalShares={100}/>); });
  await tick();
  expect(api.post).toHaveBeenCalledWith('/investment-planner/marina',
    { shares: 1, horizon: 5, assumePeriodStart: true, growth: null, rent: { startDate: null, feePercent: null } }, expect.anything());
  await tick();
  expect((api.post as jest.Mock).mock.lastCall[1].shares).toBe(2);
  await act(async () => {
    tree.root.findAllByType(TextInput).find(n => n.props.accessibilityLabel === 'Number of shares')!.props.onChangeText('4');
    button(tree, 'Period 10 years').props.onPress();
  });
  await tick();
  expect((api.post as jest.Mock).mock.lastCall[1]).toMatchObject({ shares: 4, horizon: 10 });
  expect(tree.root.findAllByType(Text).some(n => String(n.props.children).includes('New purchases are currently closed'))).toBe(true);
  await act(async () => { tree.unmount(); });
});

test('disclosures expose labeled local overrides and reset', async () => {
  (api.post as jest.Mock).mockResolvedValue(response());
  let tree!: ReactTestRenderer;
  await act(async () => { tree = create(<InvestmentPlanner propertyId="marina" name="Marina"/>); });
  await tick();
  expect(tree.root.findAllByType(TextInput)).toHaveLength(1);
  await act(async () => { button(tree, 'Advanced settings').props.onPress(); });
  const field = (label: string) => tree.root.findAllByType(TextInput).find(n => n.props.accessibilityLabel === label)!;
  await act(async () => {
    field('Stress growth (%)').props.onChangeText('-15');
    field('Base growth (%)').props.onChangeText('5');
    field('Optimistic growth (%)').props.onChangeText('9');
  });
  await tick();
  expect((api.post as jest.Mock).mock.lastCall[1].growth).toEqual({ negative: -15, base: 5, optimistic: 9 });
  await act(async () => { button(tree, 'Reset to defaults').props.onPress(); });
  await tick();
  expect((api.post as jest.Mock).mock.lastCall[1].growth).toBeNull();
  await act(async () => { tree.unmount(); });
});

test('ignores an older response and retries a failed calculation', async () => {
  let resolveOld!: (value: unknown) => void;
  (api.post as jest.Mock)
    .mockImplementationOnce(() => new Promise(resolve => { resolveOld = resolve; }))
    .mockRejectedValueOnce(new Error('offline'))
    .mockResolvedValue(response());
  let tree!: ReactTestRenderer;
  await act(async () => { tree = create(<InvestmentPlanner propertyId="marina" name="Marina"/>); });
  await tick();
  await act(async () => { button(tree, 'Period 10 years').props.onPress(); });
  await tick();
  await act(async () => { resolveOld(response(8)); });
  expect(tree.root.findAllByType(Text).some(n => String(n.props.children).includes('Retry'))).toBe(true);
  const retry = tree.root.findAll(n => typeof n.props.onPress === 'function' &&
    String(n.props.children?.props?.children).includes('Retry'))[0];
  await act(async () => { retry.props.onPress(); });
  await tick();
  expect((api.post as jest.Mock).mock.lastCall[1].horizon).toBe(10);
  await act(async () => { tree.unmount(); });
});
