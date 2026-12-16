// pdfmake 0.3 без пакета типов: только то, что использует КП в браузере (lib/quotePdfRender.ts).

declare module "pdfmake/build/pdfmake" {
  type PdfDocument = {
    download(fileName?: string): Promise<void>;
    open(win?: Window | null): Promise<void>;
    getBlob(): Promise<Blob>;
  };
  const pdfMake: {
    addVirtualFileSystem(vfs: Record<string, string>): void;
    setUrlAccessPolicy(callback: (url: string) => boolean): void;
    createPdf(docDefinition: Record<string, unknown>): PdfDocument;
  };
  export default pdfMake;
}

declare module "pdfmake/build/vfs_fonts" {
  const vfs: Record<string, string>;
  export default vfs;
}
