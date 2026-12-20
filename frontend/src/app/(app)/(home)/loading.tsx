import { HomeSkeleton } from "@/components/home-overview/HomeSkeleton";

/** Переход на главную — сразу макет «Обзора» (HomeSkeleton), блоки догружаются каждый сам. */
export default function Loading() {
  return <HomeSkeleton />;
}
