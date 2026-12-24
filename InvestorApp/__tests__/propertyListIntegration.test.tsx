import React from 'react';
import { Text } from 'react-native';
import { act, create, type ReactTestRenderer } from 'react-test-renderer';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { AuthContext } from '../src/contexts/AuthContext';
import PropertyListScreen from '../src/screens/PropertyListScreen';

const mockNavigate = jest.fn();
jest.mock('@react-navigation/native', () => ({ ...jest.requireActual('@react-navigation/native'), useNavigation: () => ({ navigate: mockNavigate }) }));
jest.mock('../src/services/properties', () => ({
  fetchPropertiesWithExtras: jest.fn(async () => [
    { id: 'marina', title: 'Marina Rental Residence', location: 'Dubai', status: 'rented', availableShares: 0, canApply: false, listingType: 'sale' },
  ]),
}));
jest.mock('../src/components/InvestmentPlanner', () => ({ __esModule: true, default: ({propertyId}: any) => require('react').createElement(require('react-native').Text, null, 'Planner ', propertyId) }));
jest.mock('../src/components/NativeInvestmentInsights', () => ({ PropertyAIInsights: ({id, onOpenAssistant}: any) =>
  require('react').createElement(require('react-native').Text, {testID: 'insight', onPress: onOpenAssistant}, 'AI Insights ', id) }));
jest.mock('react-native-swiper', () => 'Swiper');
jest.mock('react-native-video', () => 'Video');
jest.mock('react-native-vector-icons/Ionicons', () => 'Ionicons');
jest.mock('react-native-vector-icons/MaterialCommunityIcons', () => 'MaterialCommunityIcons');

test.each([false, true])('expanded rented card exposes actions for authenticated demo=%s', async isDemo => {
  const client = new QueryClient({defaultOptions: {queries: {retry: false, gcTime: 0}}});
  let tree!: ReactTestRenderer;
  await act(async () => {
    tree = create(<QueryClientProvider client={client}>
      <AuthContext.Provider value={{isGuest: false, session: {user: {id: 'owner'}, isDemo}} as any}>
        <PropertyListScreen/>
      </AuthContext.Provider>
    </QueryClientProvider>);
  });
  await act(async () => { jest.advanceTimersByTime(50); });
  const find = (id: string) => tree.root.findAll(n => n.props.testID === id && typeof n.props.onPress === 'function')[0];
  await act(async () => { find('property-expand-marina').props.onPress(); });
  expect(tree.root.findAllByType(Text).some(n => n.props.children?.includes?.('Planner '))).toBe(true);
  await act(async () => { find('insight').props.onPress(); });
  expect(mockNavigate).toHaveBeenCalledWith('Assistant', {propertyId: 'marina', question: 'Show a forecast for Marina Rental Residence'});
  const compare = find('compare-property');
  expect(compare).toBeDefined();
  await act(async () => { compare!.props.onPress(); });
  expect(mockNavigate).toHaveBeenCalledWith('PropertyComparison', {first: 'marina'});
  await act(async () => { tree.unmount(); });
  client.clear();
});
