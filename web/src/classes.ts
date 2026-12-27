interface ClassSign {
  code: string;
  name: string;
  color: string;
  ink: string;
}

const sign = (code: string, name: string, color: string, ink = '#ffffff'): ClassSign => ({ code, name, color, ink });

// the accent blue marks selection and actions, so no class uses it
// same set and order as CellClasses.Reviewable in the api
export const REVIEWABLE: Record<string, ClassSign> = {
  NEUTROPHIL: sign('NE', 'Neutrophil', '#62509c'),
  EOSINOPHIL: sign('EO', 'Eosinophil', '#a65327'),
  BASOPHIL: sign('BA', 'Basophil', '#2f3f7f'),
  LYMPHOCYTE: sign('LY', 'Lymphocyte', '#17716b'),
  MONOCYTE: sign('MO', 'Monocyte', '#566472'),
  IMMATURE_GRANULOCYTE: sign('IG', 'Immature granulocyte', '#8f3a63'),
  ERYTHROBLAST: sign('ER', 'Erythroblast', '#6f4429'),
  BLAST: sign('BL', 'Blast', '#1e293b'),
  PLATELET: sign('PL', 'Platelet', '#b4dccf', '#1e293b'),
  RBC: sign('RB', 'Red blood cell', '#b0413e'),
};

// older model versions predicted WBC without a subtype, which a reviewer cannot assign
const WBC = sign('WB', 'Untyped white cell', '#e1e7ee', '#1e293b');

export const classSign = (cellClass: string): ClassSign =>
  REVIEWABLE[cellClass] ?? (cellClass === 'WBC' ? WBC : sign('??', cellClass, '#e1e7ee', '#1e293b'));
