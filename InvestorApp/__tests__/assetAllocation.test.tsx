import React from 'react';
import { act, create, type ReactTestRenderer } from 'react-test-renderer';
import { Pressable, Text } from 'react-native';
import AssetAllocation, { prepareAllocation } from '../src/components/AssetAllocation';

const items = [{ label: 'A', value: 75 }, { label: 'B', value: 25 }];
test('calculates shares without mutating input and keeps negatives separate', () => {
  const result = prepareAllocation([...items, { label: 'Debt', value: -10 }, { label: 'Zero', value: 0 }]);
  expect(result.total).toBe(100);
  expect(result.negative).toEqual([{ label: 'Debt', value: -10 }]);
  expect(result.positive).toEqual(items);
});
test('missing values suppress misleading totals', () => {
  expect(prepareAllocation([{ label: 'Unknown', value: NaN }, ...items]).valid).toBe(false);
  expect(prepareAllocation([]).total).toBe(0);
});
test.each([false, true])('legend selection and localization, Russian %s', async russian => {
  let tree!: ReactTestRenderer;
  await act(async () => { tree = create(<AssetAllocation title="Test" description="Values" items={items} russian={russian}/>); });
  expect(tree.root.findAll(n => n.props.accessibilityRole === "button" && typeof n.props.onPress === "function")).toHaveLength(2);
  await act(async () => { tree.root.findAll(n => n.props.accessibilityRole === "button" && typeof n.props.onPress === "function")[1].props.onPress(); });
  expect(tree.root.findAll(n => n.props.accessibilityRole === "button" && typeof n.props.onPress === "function")[1].props.accessibilityState.selected).toBe(true);
  expect(tree.root.findAllByType(Text).some(n => JSON.stringify(n.props.children).includes('25'))).toBe(true);
  await act(async () => { tree.unmount(); });
});
