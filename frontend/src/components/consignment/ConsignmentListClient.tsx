'use client';

import { useEffect, useState } from 'react';
import Link from 'next/link';
import { useRouter } from 'next/navigation';
import { FiPlus } from 'react-icons/fi';
import { useTopbar } from '@/components/topbar/TopbarContext';
import LoadingSpinner from '@/components/ui/LoadingSpinner';
import {
  fetchConsignmentTransfers,
  type ConsignmentTransferListItem,
} from '@/lib/api/consignment';

function formatDate(value: string): string {
  const d = new Date(value);
  if (Number.isNaN(d.getTime())) return value;
  return d.toLocaleDateString('be-BY', { timeZone: 'Europe/Warsaw' });
}

export default function ConsignmentListClient() {
  const router = useRouter();
  const { setTopbarButtons, setTopbarPage } = useTopbar();
  const [rows, setRows] = useState<ConsignmentTransferListItem[]>([]);
  const [loading, setLoading] = useState(true);
  const [error, setError] = useState<string | null>(null);

  useEffect(() => {
    setTopbarPage({
      title: 'Рэалізацыя',
      subtitle: loading ? 'Загрузка…' : `Перадачы (${rows.length})`,
    });
    setTopbarButtons([
      {
        label: 'Новая перадача',
        icon: <FiPlus />,
        onClick: () => router.push('/consignment/new'),
        variant: 'primary',
      },
    ]);
    return () => {
      setTopbarButtons([]);
      setTopbarPage(null);
    };
  }, [loading, rows.length, router, setTopbarButtons, setTopbarPage]);

  useEffect(() => {
    let cancelled = false;
    setLoading(true);
    setError(null);
    fetchConsignmentTransfers()
      .then((data) => {
        if (!cancelled) setRows(data);
      })
      .catch((err: unknown) => {
        if (!cancelled) {
          setError(err instanceof Error ? err.message : 'Памылка загрузкі');
        }
      })
      .finally(() => {
        if (!cancelled) setLoading(false);
      });
    return () => {
      cancelled = true;
    };
  }, []);

  if (loading) return <LoadingSpinner label="Загрузка перадач..." />;
  if (error) {
    return (
      <p className="rounded-lg border border-red-200 bg-red-50 px-3 py-2 text-sm text-red-800">
        {error}
      </p>
    );
  }

  if (rows.length === 0) {
    return (
      <div className="rounded-xl border border-dashed border-gray-300 bg-white px-6 py-12 text-center">
        <p className="text-sm text-gray-600">
          Перадач на рэалізацыю пакуль няма.
        </p>
        <button
          type="button"
          onClick={() => router.push('/consignment/new')}
          className="mt-4 rounded-lg bg-primary px-4 py-2 text-sm font-medium text-white hover:bg-primary/90"
        >
          Стварыць першую
        </button>
      </div>
    );
  }

  return (
    <div className="overflow-hidden rounded-xl border border-gray-200 bg-white">
      <table className="min-w-full divide-y divide-gray-100 text-sm">
        <thead className="bg-gray-50 text-left text-xs font-semibold uppercase tracking-wide text-gray-500">
          <tr>
            <th className="px-4 py-3">Дата</th>
            <th className="px-4 py-3">Прадавец</th>
            <th className="px-4 py-3 text-right">Колькасць</th>
            <th className="px-4 py-3 text-right">Засталося</th>
            <th className="px-4 py-3">Склад</th>
          </tr>
        </thead>
        <tbody className="divide-y divide-gray-100">
          {rows.map((row) => (
            <tr key={row.id} className="hover:bg-gray-50">
              <td className="px-4 py-3">
                <Link
                  href={`/consignment/${row.id}`}
                  className="font-medium text-primary hover:underline"
                >
                  {formatDate(row.transferredAtUtc)}
                </Link>
                <div className="text-xs text-gray-500">#{row.id}</div>
              </td>
              <td className="px-4 py-3">
                <div className="font-medium text-gray-900">
                  {row.sellerName}
                </div>
                <div className="text-xs text-gray-500">
                  {row.sellerCountryCode}
                </div>
              </td>
              <td className="px-4 py-3 text-right tabular-nums">
                {row.totalQuantity}
                <div className="text-xs text-gray-500">
                  {row.lineCount} паз.
                </div>
              </td>
              <td className="px-4 py-3 text-right tabular-nums text-gray-900">
                {row.remainingQuantity}
              </td>
              <td className="px-4 py-3 text-gray-700">
                {row.decreaseStock ? 'Спісана' : 'Без спісання'}
              </td>
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  );
}
