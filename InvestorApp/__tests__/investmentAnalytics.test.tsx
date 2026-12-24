import React from 'react';
import { Buffer } from 'buffer';
import { act, create, type ReactTestRenderer } from 'react-test-renderer';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AuthContext } from '../src/contexts/AuthContext';
import api from '../src/api';
import { MarketplaceAnalytics, PortfolioAnalytics } from '../src/components/InvestmentAnalytics';

jest.mock('../src/api', () => ({ __esModule: true, default: { get: jest.fn() } }));
jest.mock('../src/contexts/AuthContext', () => ({ AuthContext: require('react').createContext({}) }));
jest.mock('react-native-chart-kit', () => ({ LineChart: () => null }));

const owner = '11111111-1111-1111-1111-111111111111';
const token = (demo: boolean) => 'header.' + Buffer.from(JSON.stringify({ sub: owner, isDemo: demo })).toString('base64') + '.signature';
const position = { propertyId: 'marina', title: 'Marina Rental Residence', shares: 2, listedShares: 1, value: 1000, listedValue: 500 };
const period = { trades: 2, shares: 3, volume: 600 };
const item = { propertyId: 'marina', title: 'Marina Rental Residence', activeListings: 2, listedShares: 5,
  minOfferPrice: 100, maxOfferPrice: 200, averageOfferPrice: 160, last30: period, last90: period,
  history: [{ date: '2026-12-01', price: 125 }] };
const empty = { ...item, propertyId: 'downtown', title: 'Downtown Residence', activeListings: 0, listedShares: 0,
  minOfferPrice: null, maxOfferPrice: null, averageOfferPrice: null, history: [],
  last30: { trades: 0, shares: 0, volume: 0 }, last90: { trades: 0, shares: 0, volume: 0 } };

test('portfolio and market analytics preserve nulls and zeroes and scope requests by account', async () => {
  jest.useRealTimers();
  const calls = api.get as jest.Mock;
  calls.mockImplementation((path, config) => Promise.resolve({ data: path.endsWith('portfolio')
    ? { demo: config.investmentDemo, propertyCount: 1, total: config.investmentDemo ? null : 1000,
        listedValue: 500, largest: config.investmentDemo ? null : position, largestPercent: config.investmentDemo ? null : 100,
        positions: [{ ...position, value: config.investmentDemo ? null : 1000 }] }
    : { demo: config.investmentDemo, activeListings: 2, listedShares: 5, items: [item, empty] } }));
  const client = new QueryClient({ defaultOptions: { queries: { retry: false, gcTime: 0 } } });
  const screen = (demo: boolean) => <QueryClientProvider client={client}><AuthContext.Provider
    value={{ session: { accessToken: token(demo) } } as React.ContextType<typeof AuthContext>}>
    <PortfolioAnalytics/><MarketplaceAnalytics/>
  </AuthContext.Provider></QueryClientProvider>;
  let tree!: ReactTestRenderer;
  const settle = async () => { await act(async () => { await new Promise(resolve => setTimeout(resolve, 30)); }); };
  const labels = () => JSON.stringify(tree.toJSON());
  const press = async (label: string) => {
    const button = tree.root.findAll(n => n.props.accessibilityRole === 'button' && typeof n.props.onPress === 'function')
      .find(n => n.findAll(c => c.props.children === label).length > 0);
    expect(button).toBeDefined();
    await act(async () => button!.props.onPress());
  };
  try {
    await act(async () => { tree = create(screen(false)); });
    await settle();
    expect(labels()).toContain('Portfolio by property');
    expect(labels()).toContain('$1,000.00');
    expect(labels()).toContain('Largest position');
    expect(labels()).toContain('$160.00');
    expect(labels()).toContain('$125.00');
    await press('Property · Marina Rental Residence');
    await press('Downtown Residence');
    expect(labels()).toContain('No completed sale price history');
    expect(labels()).toContain('Unavailable');
    expect(labels()).toContain('$0.00');
    await act(async () => tree.update(screen(true)));
    await settle();
    expect(labels()).toContain('Portfolio allocation unavailable.');
    expect(labels()).toContain('Demo');
    expect(calls).toHaveBeenCalledWith('/analytics/portfolio', expect.objectContaining({ investmentOwner: owner, investmentDemo: true }));
    expect(calls).toHaveBeenCalledWith('/analytics/marketplace', expect.objectContaining({ investmentOwner: owner, investmentDemo: false }));
  } finally {
    if (tree) await act(async () => tree.unmount());
    client.clear();
  }
});
