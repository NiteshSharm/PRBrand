import type {
  ExecutiveCapabilitiesDto,
  InvitationDto,
  MemberDto,
  OrganizationDto,
  SessionDto,
} from '../api'
import { executive, ids, ownerSession, workspace } from './fixtures'

export const noCapabilities: ExecutiveCapabilitiesDto = {
  readPrivate: false,
  manageKnowledge: false,
  clear: false,
  draft: false,
  approve: false,
  internalReference: false,
}
export const adminSession: SessionDto = {
  ...ownerSession,
  csrfToken: 'admin-token',
  user: { id: ids.admin, name: 'Alex Brooks', email: 'alex@example.test' },
  workspaces: [{ ...workspace, roles: ['admin'], executiveIds: [] }],
}
export const organization: OrganizationDto = {
  id: ids.organization,
  name: workspace.organizationName,
  version: 1,
}
export const adminProfile = {
  ...executive,
  audience: '',
  positioning: '',
  examples: '',
  sensitiveTopics: '',
  capabilities: noCapabilities,
}
export const otherProfile = { ...adminProfile, id: ids.otherExecutive, name: 'Jordan Ellis' }
export const adminMember: MemberDto = {
  account: { id: ids.admin, name: 'Alex Brooks', email: 'alex@example.test' },
  active: true,
  roles: ['admin'],
  executiveIds: [],
  scopedGrants: [],
  version: 8,
}
export const ownerMember: MemberDto = {
  account: { id: ids.owner, name: 'Avery Morgan', email: 'avery@example.test' },
  active: true,
  roles: ['executive', 'editor', 'approver'],
  executiveIds: [ids.executive],
  scopedGrants: [
    {
      executiveId: ids.executive,
      roles: ['executive', 'editor', 'approver'],
      privateReference: false,
    },
  ],
  version: 12,
}
export const editorMember: MemberDto = {
  account: { id: ids.editor, name: 'Sam Rivera', email: 'sam@example.test' },
  active: true,
  roles: ['editor', 'approver'],
  executiveIds: [ids.executive, ids.otherExecutive],
  scopedGrants: [
    { executiveId: ids.executive, roles: ['editor'], privateReference: false },
    { executiveId: ids.otherExecutive, roles: ['approver'], privateReference: true },
  ],
  version: 19,
}
export const invitation: InvitationDto = {
  id: '90000000-0000-0000-0000-000000000001',
  email: 'recipient@example.test',
  roles: [],
  executiveIds: [ids.executive],
  scopedGrants: [{ executiveId: ids.executive, roles: ['editor'] }],
  expiresAt: '2026-12-03T12:00:00Z',
  status: 'pending',
  version: 3,
}
