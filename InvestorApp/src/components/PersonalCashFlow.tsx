import React, { useContext, useEffect, useState } from 'react';
import { Pressable, Text, View } from 'react-native';
import api from '../api';
import { AuthContext } from '../contexts/AuthContext';
import AssetAllocation from './AssetAllocation';

type Flow = { type: string; amount: number };
type Data = { demo: boolean; complete: boolean; inflows: Flow[]; outflows: Flow[] };
export default function PersonalCashFlow() {
  const { session } = useContext(AuthContext);
  const token = session?.accessToken;
  const [result, setResult] = useState<{ token: string; data?: Data; error?: boolean }>();
  const [attempt, setAttempt] = useState(0);
  useEffect(() => {
    if (!token) return;
    const controller = new AbortController();
    void api.get<Data>('/personal-cash-flow', { signal: controller.signal, silentLoading: true, silentError: true } as any)
      .then(r => {
        const d = r.data;
        const valid = d && typeof d.complete === 'boolean' && Array.isArray(d.inflows) && Array.isArray(d.outflows) &&
          [...d.inflows, ...d.outflows].every(f => typeof f.type === 'string' && Number.isFinite(f.amount) && f.amount >= 0);
        if (!controller.signal.aborted) setResult(valid ? { token, data: d } : { token, error: true });
      })
      .catch(() => { if (!controller.signal.aborted) setResult({ token, error: true }); });
    return () => controller.abort();
  }, [token, attempt]);
  const data = result?.token === token ? result?.data : undefined;
  if (!token) return null;
  if (result?.token === token && result.error) return <Pressable accessibilityRole="button" onPress={() => {
    setResult(undefined); setAttempt(n => n + 1);
  }}><Text>Cash flow unavailable · Retry</Text></Pressable>;
  if (!data) return <Text>Loading cash flow…</Text>;
  if (!data.complete) return <Text>Cash flow is incomplete. Some transactions could not be classified.</Text>;
  if (!data.inflows.length && !data.outflows.length) return <Text>No recorded cash flows in this period.</Text>;
  const rows = (flows: Flow[]) => flows.map(f => ({ id: f.type, label: f.type, value: f.amount }));
  return <View style={{ gap: 8 }}>
    <AssetAllocation title="Recorded cash inflows" description="Selected transaction categories over the last 12 calendar months, in USD."
      items={data ? rows(data.inflows) : []}/>
    <AssetAllocation title="Recorded cash outflows" description="Selected transaction categories over the same period. Purchases and withdrawals are cash movements."
      items={data ? rows(data.outflows) : []}/>
  </View>;
}
