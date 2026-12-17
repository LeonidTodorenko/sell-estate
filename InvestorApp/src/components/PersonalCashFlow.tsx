import React, { useContext, useEffect, useState } from 'react';
import { View } from 'react-native';
import api from '../api';
import { AuthContext } from '../contexts/AuthContext';
import AssetAllocation from './AssetAllocation';

type Flow = { type: string; amount: number };
type Data = { demo: boolean; inflows: Flow[]; outflows: Flow[] };
export default function PersonalCashFlow() {
  const { session } = useContext(AuthContext);
  const token = session?.accessToken;
  const [result, setResult] = useState<{ token: string; data: Data }>();
  useEffect(() => {
    if (!token) return;
    const controller = new AbortController();
    void api.get<Data>('/personal-cash-flow', { signal: controller.signal, silentLoading: true, silentError: true } as any)
      .then(r => { if (!controller.signal.aborted) setResult({ token, data: r.data }); })
      .catch(() => { if (!controller.signal.aborted) setResult({ token, data: { demo: !!session?.isDemo, inflows: [], outflows: [] } }); });
    return () => controller.abort();
  }, [token, session?.isDemo]);
  const data = result?.token === token ? result?.data : undefined;
  const rows = (flows: Flow[]) => flows.map(f => ({ id: f.type, label: f.type, value: f.amount }));
  return <View style={{ gap: 8 }}>
    <AssetAllocation title="Recorded cash inflows" description="Selected transaction categories over the last 12 calendar months, in USD."
      items={data ? rows(data.inflows) : []}/>
    <AssetAllocation title="Recorded cash outflows" description="Selected transaction categories over the same period. Purchases and withdrawals are cash movements."
      items={data ? rows(data.outflows) : []}/>
  </View>;
}
