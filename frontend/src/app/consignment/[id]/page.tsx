import ConsignmentDetailClient from '@/components/consignment/ConsignmentDetailClient';

export default async function ConsignmentDetailPage({
  params,
}: {
  params: Promise<{ id: string }>;
}) {
  const { id } = await params;
  const transferId = Number(id);
  return (
    <ConsignmentDetailClient
      transferId={Number.isFinite(transferId) ? transferId : 0}
    />
  );
}
