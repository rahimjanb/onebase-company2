/** «График отгрузок» грузится: скелетоны шапки, карточек месяца и недели, календаря (десктоп) и ленты дней со списком дилеров (телефон). */
export default function Loading() {
  const bar = "animate-pulse rounded-md bg-muted";
  return (
    <div data-palette="sales-secondary" className="min-h-full" aria-busy="true">
      <div className="mx-auto max-w-[1800px] px-4 pt-6 sm:px-6 max-lg:pt-3">
        <div className={`${bar} h-4 w-56`} />
        <div className={`${bar} mt-3 h-8 w-64`} />
        <div className={`${bar} mt-2 h-4 w-96 max-w-full`} />
      </div>
      <div className="mx-auto max-w-[1800px] space-y-4 px-4 pb-10 pt-[18px] sm:px-6">
        <div className="grid gap-4 lg:grid-cols-[minmax(0,1fr)_460px]">
          {[0, 1].map((i) => (
            <div key={i} className="rounded-[20px] border border-line bg-surface p-4 lg:p-6">
              <div className={`${bar} h-5 w-40`} />
              <div className="mt-5 grid grid-cols-2 gap-4 lg:grid-cols-4">
                {Array.from({ length: i ? 2 : 4 }, (_, k) => (
                  <div key={k} className={k > 1 ? "max-lg:hidden" : undefined}>
                    <div className={`${bar} h-3.5 w-24`} />
                    <div className={`${bar} mt-3 h-8 w-28`} />
                  </div>
                ))}
              </div>
              <div className={`${bar} mt-6 h-2.5 w-full rounded-full`} />
            </div>
          ))}
        </div>
        <div className="rounded-[20px] border border-line bg-surface max-lg:hidden">
          <div className="px-6 pb-4 pt-5">
            <div className={`${bar} h-5 w-52`} />
            <div className={`${bar} mt-4 h-7 w-[560px] max-w-full`} />
          </div>
          {Array.from({ length: 10 }, (_, r) => (
            <div key={r} className="flex h-[38px] items-center gap-2 border-t border-line px-6">
              <div className={`${bar} h-4 w-36`} />
              <div className="flex flex-1 gap-1.5">
                {Array.from({ length: 26 }, (_, c) => (
                  <div key={c} className={`h-6 flex-1 rounded-[6px] ${(r + c) % 3 ? "" : "animate-pulse bg-muted"}`} />
                ))}
              </div>
            </div>
          ))}
        </div>
        <div className="space-y-3 lg:hidden">
          <div className="no-scrollbar -mx-4 flex gap-2 overflow-hidden px-4">
            {Array.from({ length: 7 }, (_, i) => (
              <div key={i} className={`${bar} h-[92px] w-14 shrink-0 rounded-xl`} />
            ))}
          </div>
          {Array.from({ length: 5 }, (_, i) => (
            <div key={i} className="rounded-[18px] border border-line bg-surface p-4">
              <div className={`${bar} h-4 w-40`} />
              <div className={`${bar} mt-3 h-4 w-full`} />
              <div className={`${bar} mt-3 h-3.5 w-48`} />
            </div>
          ))}
        </div>
      </div>
    </div>
  );
}
