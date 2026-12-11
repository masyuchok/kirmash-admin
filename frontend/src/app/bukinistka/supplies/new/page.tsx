import BukinistkaNewSupplyClient from '@/components/bukinistka/BukinistkaNewSupplyClient';
import type { Metadata } from 'next';

export const metadata: Metadata = {
  title: 'Новая пастаўка ад Кірмаша | Bukinistka',
};

export default function BukinistkaNewSupplyPage() {
  return <BukinistkaNewSupplyClient />;
}
