import React from 'react';
import { act, create, type ReactTestRenderer } from 'react-test-renderer';
import api from '../src/api';
import InvestmentPlanner from '../src/components/InvestmentPlanner';

jest.mock('../src/api', () => ({ __esModule: true, default: { post: jest.fn() } }));

test('planner requests a server calculation for the selected property and horizon', async () => {
  jest.useFakeTimers();
  (api.post as jest.Mock).mockResolvedValue({ data: { demo: false, balance: 100, availableShares: 4,
    cost: 200, additionalFunds: 100, remainingBalance: -100, current: [], projected: [], forecast: null } });
  let tree!: ReactTestRenderer;
  await act(async () => { tree = create(<InvestmentPlanner propertyId="property" name="Marina"/>); });
  const buttons = () => tree.root.findAll(n => n.props.accessibilityRole === 'button' && typeof n.props.onPress === 'function');
  expect(api.post).not.toHaveBeenCalled();
  await act(async () => { buttons()[0].props.onPress(); });
  await act(async () => { jest.advanceTimersByTime(400); });
  expect(api.post).toHaveBeenCalledWith('/investment-planner/property',
    { shares: 1, horizon: 5, assumePeriodStart: true, growth: null, rent: { startDate: null, feePercent: null } }, expect.anything());
  await act(async () => { buttons()[1].props.onPress(); });
  await act(async () => { jest.advanceTimersByTime(400); });
  expect(api.post).toHaveBeenLastCalledWith('/investment-planner/property',
    { shares: 1, horizon: 1, assumePeriodStart: true, growth: null, rent: { startDate: null, feePercent: null } }, expect.anything());
  await act(async () => { tree.unmount(); });
  jest.useRealTimers();
});
