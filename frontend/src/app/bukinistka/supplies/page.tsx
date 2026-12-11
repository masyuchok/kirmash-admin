import BukinistkaSuppliesClient from '@/components/bukinistka/BukinistkaSuppliesClient';
import type { Metadata } from 'next';

export const metadata: Metadata = {
  title: 'Пастаўкі | Bukinistka',
};

export default function BukinistkaSuppliesPage() {
  return <BukinistkaSuppliesClient />;
}
