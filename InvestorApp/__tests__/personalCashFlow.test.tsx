import React from 'react';
import { act, create, type ReactTestRenderer } from 'react-test-renderer';
import api from '../src/api';
import PersonalCashFlow from '../src/components/PersonalCashFlow';

jest.mock('../src/api', () => ({ __esModule: true, default: { get: jest.fn() } }));
jest.mock('../src/contexts/AuthContext', () => ({ AuthContext: require('react').createContext({ session: { accessToken: 'test' } }) }));
jest.mock('../src/components/AssetAllocation', () => () => null);

test.each([
  ['error', 'Cash flow unavailable'],
  ['incomplete', 'Cash flow is incomplete'],
  ['empty', 'No recorded cash flows'],
  ['malformed', 'Cash flow unavailable'],
])('distinguishes %s cash flow', async (mode, expected) => {
  if (mode === 'error') (api.get as jest.Mock).mockRejectedValueOnce(new Error('offline'));
  else (api.get as jest.Mock).mockResolvedValueOnce({ data: mode === 'malformed' ? {} :
    { complete: mode !== 'incomplete', inflows: [], outflows: [] } });
  let tree!: ReactTestRenderer;
  await act(async () => { tree = create(<PersonalCashFlow/>); });
  expect(JSON.stringify(tree.toJSON())).toContain(expected);
  await act(async () => tree.unmount());
});
