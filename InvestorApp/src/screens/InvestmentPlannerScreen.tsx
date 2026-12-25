import React from 'react';
import { ScrollView, StyleSheet } from 'react-native';
import type { NativeStackScreenProps } from '@react-navigation/native-stack';
import type { RootStackParamList } from '../navigation/AppNavigator';
import InvestmentPlanner from '../components/InvestmentPlanner';
import theme from '../constants/theme';

export default function InvestmentPlannerScreen({ route }: NativeStackScreenProps<RootStackParamList, 'InvestmentPlanner'>) {
  const { propertyId, name, totalShares } = route.params;
  return <ScrollView style={styles.page} contentContainerStyle={styles.content} keyboardShouldPersistTaps="handled">
    <InvestmentPlanner key={propertyId} propertyId={propertyId} name={name} totalShares={totalShares}/>
  </ScrollView>;
}

const styles = StyleSheet.create({
  page: { flex: 1, backgroundColor: theme.colors.background },
  content: { padding: 12, paddingBottom: 28 },
});
