// Formal Dafny specification for Fog's security TCB:
// vNamespaces (path confinement & bounded 9P export),
// vProcesses (rfork capability attenuation & generation revocation),
// and vKernel (mediated attach, bind/mount, and walk/open).

module FogSecurity {

  // =========================================================================
  // 1. vNamespaces: Path Confinement & Bounded Export
  // =========================================================================

  type Segment = string
  type Path = seq<Segment>

  // A 9P walk name (walk(5)) never holds '/' or NUL: a segment that did would be
  // several path elements, or a truncated one, once the path is spelled as a string.
  predicate IsWalkableSegment(s: Segment) {
    forall i :: 0 <= i < |s| ==> s[i] != '/' && s[i] != '\0'
  }

  predicate IsWalkablePath(p: Path) {
    forall i :: 0 <= i < |p| ==> IsWalkableSegment(p[i])
  }

  predicate IsSafeSegment(s: Segment) {
    |s| > 0 && s != "." && s != ".." && IsWalkableSegment(s)
  }

  predicate IsCanonicalPath(p: Path) {
    forall i :: 0 <= i < |p| ==> IsSafeSegment(p[i])
  }

  predicate HasPrefix(p: Path, prefix: Path) {
    |prefix| <= |p| && p[..|prefix|] == prefix
  }

  // Normalize a relative walk starting from `base` while confining it inside `root`.
  // Any ".." that would step above `root` is clamped at `root` (never escapes).
  function NormalizeStep(acc: Path, rootLen: nat, seg: Segment): Path
    requires rootLen <= |acc|
    requires IsWalkableSegment(seg)
    ensures rootLen <= |NormalizeStep(acc, rootLen, seg)|
  {
    if seg == "" || seg == "." then
      acc
    else if seg == ".." then
      if |acc| > rootLen then acc[..|acc|-1] else acc
    else
      acc + [seg]
  }

  function ResolveConfined(root: Path, base: Path, rel: Path): Path
    requires IsCanonicalPath(root)
    requires IsCanonicalPath(base)
    requires HasPrefix(base, root)
    requires IsWalkablePath(rel)
    ensures IsCanonicalPath(ResolveConfined(root, base, rel))
    ensures HasPrefix(ResolveConfined(root, base, rel), root)
  {
    ResolveConfinedLoop(root, base, rel, 0)
  }

  function ResolveConfinedLoop(root: Path, cur: Path, rel: Path, idx: nat): Path
    requires idx <= |rel|
    requires IsCanonicalPath(root)
    requires IsCanonicalPath(cur)
    requires HasPrefix(cur, root)
    requires IsWalkablePath(rel)
    ensures IsCanonicalPath(ResolveConfinedLoop(root, cur, rel, idx))
    ensures HasPrefix(ResolveConfinedLoop(root, cur, rel, idx), root)
    decreases |rel| - idx
  {
    if idx == |rel| then
      cur
    else
      var next := NormalizeStep(cur, |root|, rel[idx]);
      assert HasPrefix(next, root);
      assert IsCanonicalPath(next);
      ResolveConfinedLoop(root, next, rel, idx + 1)
  }

  // BoundedNamespaceExport invariants (mirrors NinePSharp.Fog.Namespaces.BoundedNamespaceExport)
  datatype ExportLimits = ExportLimits(
    maxSessions: nat,
    fidsPerSession: nat,
    requestsPerSession: nat,
    maxMessageSize: nat
  )

  predicate ValidLimits(l: ExportLimits) {
    l.maxSessions > 0 &&
    l.fidsPerSession > 0 &&
    l.requestsPerSession > 0 &&
    l.maxMessageSize >= 256
  }

  datatype SessionState = SessionState(
    negotiatedSize: nat,
    fids: nat,
    pending: nat,
    flushes: nat,
    expired: bool
  )

  // Core safety invariant: at most 1 reserved flush slot, non-flush pending <= requestsPerSession
  predicate ValidSession(s: SessionState, l: ExportLimits) {
    ValidLimits(l) &&
    s.negotiatedSize <= l.maxMessageSize &&
    s.fids <= l.fidsPerSession &&
    s.flushes <= 1 &&
    s.flushes <= s.pending &&
    (s.pending - s.flushes) <= l.requestsPerSession
  }

  datatype DispatchVerdict = Allow | Reject(reason: string)

  function CheckExportAdmission(
    s: SessionState,
    l: ExportLimits,
    msgSize: nat,
    isFlush: bool,
    allocatesNewFid: bool
  ): DispatchVerdict
    requires ValidSession(s, l)
  {
    if s.negotiatedSize == 0 then Reject("not-ready")
    else if s.expired then Reject("denied")
    else if msgSize > s.negotiatedSize then Reject("invalid-request")
    else if isFlush && s.flushes != 0 then Reject("busy")
    else if !isFlush && (s.pending - s.flushes) >= l.requestsPerSession then Reject("busy")
    else if allocatesNewFid && s.fids >= l.fidsPerSession then Reject("limit")
    else Allow
  }

  function AdmitRequest(
    s: SessionState,
    l: ExportLimits,
    msgSize: nat,
    isFlush: bool,
    allocatesNewFid: bool
  ): SessionState
    requires ValidSession(s, l)
    requires CheckExportAdmission(s, l, msgSize, isFlush, allocatesNewFid) == Allow
    ensures ValidSession(AdmitRequest(s, l, msgSize, isFlush, allocatesNewFid), l)
  {
    SessionState(
      s.negotiatedSize,
      if allocatesNewFid then s.fids + 1 else s.fids,
      s.pending + 1,
      if isFlush then s.flushes + 1 else s.flushes,
      s.expired
    )
  }

  // =========================================================================
  // 2. vProcesses: Capabilities, Rfork Attenuation & Generation Revocation
  // =========================================================================

  datatype Capability = Capability(
    canRead: bool,
    canWrite: bool,
    canExec: bool,
    canMount: bool
  )

  predicate CapSubset(child: Capability, parent: Capability) {
    (child.canRead ==> parent.canRead) &&
    (child.canWrite ==> parent.canWrite) &&
    (child.canExec ==> parent.canExec) &&
    (child.canMount ==> parent.canMount)
  }

  function AttenuateCap(parent: Capability, requested: Capability, nomnt: bool): Capability
    ensures CapSubset(AttenuateCap(parent, requested, nomnt), parent)
    ensures nomnt ==> !AttenuateCap(parent, requested, nomnt).canMount
  {
    Capability(
      parent.canRead && requested.canRead,
      parent.canWrite && requested.canWrite,
      parent.canExec && requested.canExec,
      parent.canMount && requested.canMount && !nomnt
    )
  }

  datatype VProcess = VProcess(
    pid: nat,
    parentPid: nat,
    principal: string,
    nsRoot: Path,
    cap: Capability,
    policyGen: nat,
    nomnt: bool,
    alive: bool
  )

  predicate ValidProcess(p: VProcess, authorityGen: nat) {
    IsCanonicalPath(p.nsRoot) &&
    p.policyGen <= authorityGen &&
    (p.nomnt ==> !p.cap.canMount)
  }

  // Rfork: child inherits confined root (must stay inside parent's nsRoot),
  // monotonically attenuated capabilities, and sticky nomnt flag.
  function RforkProcess(
    parent: VProcess,
    childPid: nat,
    subRootRel: Path,
    requestedCap: Capability,
    addNomnt: bool,
    authorityGen: nat
  ): VProcess
    requires ValidProcess(parent, authorityGen)
    requires IsWalkablePath(subRootRel)
    ensures var child := RforkProcess(parent, childPid, subRootRel, requestedCap, addNomnt, authorityGen);
      ValidProcess(child, authorityGen) &&
      HasPrefix(child.nsRoot, parent.nsRoot) &&
      CapSubset(child.cap, parent.cap) &&
      (parent.nomnt ==> child.nomnt)
  {
    var effectiveNomnt := parent.nomnt || addNomnt;
    var childRoot := ResolveConfined(parent.nsRoot, parent.nsRoot, subRootRel);
    var childCap := AttenuateCap(parent.cap, requestedCap, effectiveNomnt);
    VProcess(
      childPid,
      parent.pid,
      parent.principal,
      childRoot,
      childCap,
      parent.policyGen,
      effectiveNomnt,
      parent.alive
    )
  }

  // =========================================================================
  // 3. vKernel: Mediated Syscalls & Policy Generation Revocation
  // =========================================================================

  datatype KernelState = KernelState(
    authorityGen: nat,
    limits: ExportLimits
  )

  predicate ValidKernel(k: KernelState) {
    ValidLimits(k.limits)
  }

  function BumpPolicyGeneration(k: KernelState, nextGen: nat): KernelState
    requires ValidKernel(k)
    requires nextGen > k.authorityGen
    ensures ValidKernel(BumpPolicyGeneration(k, nextGen))
    ensures BumpPolicyGeneration(k, nextGen).authorityGen > k.authorityGen
  {
    KernelState(nextGen, k.limits)
  }

  // Mediated Walk/Open: requires alive process, current policy generation,
  // held capability covers requested access, and resolved path stays inside nsRoot.
  function MediatedOpen(
    k: KernelState,
    p: VProcess,
    currentDir: Path,
    relTarget: Path,
    needRead: bool,
    needWrite: bool,
    needExec: bool
  ): (DispatchVerdict, Path)
    requires ValidKernel(k)
    requires ValidProcess(p, k.authorityGen)
    requires IsCanonicalPath(currentDir)
    requires HasPrefix(currentDir, p.nsRoot)
    requires IsWalkablePath(relTarget)
    ensures var (verdict, resolved) := MediatedOpen(k, p, currentDir, relTarget, needRead, needWrite, needExec);
      verdict == Allow ==> (
        p.alive &&
        p.policyGen == k.authorityGen &&
        HasPrefix(resolved, p.nsRoot) &&
        (needRead ==> p.cap.canRead) &&
        (needWrite ==> p.cap.canWrite) &&
        (needExec ==> p.cap.canExec)
      )
  {
    var resolved := ResolveConfined(p.nsRoot, currentDir, relTarget);
    if !p.alive then
      (Reject("process-dead"), resolved)
    else if p.policyGen != k.authorityGen then
      (Reject("policy-revoked"), resolved)
    else if (needRead && !p.cap.canRead) || (needWrite && !p.cap.canWrite) || (needExec && !p.cap.canExec) then
      (Reject("denied"), resolved)
    else
      (Allow, resolved)
  }

  // Mediated Bind/Mount: impossible when nomnt is set or canMount is false or policy is stale.
  function MediatedMount(
    k: KernelState,
    p: VProcess,
    mountPointRel: Path
  ): (DispatchVerdict, Path)
    requires ValidKernel(k)
    requires ValidProcess(p, k.authorityGen)
    requires IsWalkablePath(mountPointRel)
    ensures var (verdict, target) := MediatedMount(k, p, mountPointRel);
      verdict == Allow ==> (
        p.alive &&
        p.policyGen == k.authorityGen &&
        !p.nomnt &&
        p.cap.canMount &&
        HasPrefix(target, p.nsRoot)
      )
  {
    var target := ResolveConfined(p.nsRoot, p.nsRoot, mountPointRel);
    if !p.alive then
      (Reject("process-dead"), target)
    else if p.policyGen != k.authorityGen then
      (Reject("policy-revoked"), target)
    else if p.nomnt || !p.cap.canMount then
      (Reject("nomnt-denied"), target)
    else
      (Allow, target)
  }

  // =========================================================================
  // 4. Security properties of the mediated operations
  // =========================================================================

  // A frame larger than the negotiated size is refused, whatever else is true of it.
  lemma OversizeIsAlwaysRefused(s: SessionState, l: ExportLimits, msgSize: nat, isFlush: bool, allocatesNewFid: bool)
    requires ValidSession(s, l)
    requires msgSize > s.negotiatedSize
    ensures CheckExportAdmission(s, l, msgSize, isFlush, allocatesNewFid) != Allow
  {
  }

  // An expired session admits nothing, not even a flush.
  lemma ExpiredIsAlwaysRefused(s: SessionState, l: ExportLimits, msgSize: nat, isFlush: bool, allocatesNewFid: bool)
    requires ValidSession(s, l)
    requires s.expired
    ensures CheckExportAdmission(s, l, msgSize, isFlush, allocatesNewFid) != Allow
  {
  }

  // A session at its fid bound cannot allocate another fid.
  lemma FidBoundIsHard(s: SessionState, l: ExportLimits, msgSize: nat, isFlush: bool)
    requires ValidSession(s, l)
    requires s.fids >= l.fidsPerSession
    ensures CheckExportAdmission(s, l, msgSize, isFlush, true) != Allow
  {
  }

  // The reserved flush slot holds one flush: a second waits for none.
  lemma OneFlushAtATime(s: SessionState, l: ExportLimits, msgSize: nat, allocatesNewFid: bool)
    requires ValidSession(s, l)
    requires s.flushes == 1
    ensures CheckExportAdmission(s, l, msgSize, true, allocatesNewFid) != Allow
  {
  }

  datatype Request = Request(msgSize: nat, isFlush: bool, allocatesNewFid: bool)

  // Admit a run of requests in order, dropping those refused: no run, however long, leaves the bounds.
  function AdmitAll(s: SessionState, l: ExportLimits, reqs: seq<Request>): SessionState
    requires ValidSession(s, l)
    ensures ValidSession(AdmitAll(s, l, reqs), l)
    ensures AdmitAll(s, l, reqs).fids <= l.fidsPerSession
    ensures AdmitAll(s, l, reqs).flushes <= 1
    ensures AdmitAll(s, l, reqs).pending - AdmitAll(s, l, reqs).flushes <= l.requestsPerSession
    decreases |reqs|
  {
    if |reqs| == 0 then
      s
    else
      var r := reqs[0];
      var next :=
        if CheckExportAdmission(s, l, r.msgSize, r.isFlush, r.allocatesNewFid) == Allow
        then AdmitRequest(s, l, r.msgSize, r.isFlush, r.allocatesNewFid)
        else s;
      AdmitAll(next, l, reqs[1..])
  }

  lemma PrefixTransitive(a: Path, b: Path, c: Path)
    requires HasPrefix(a, b)
    requires HasPrefix(b, c)
    ensures HasPrefix(a, c)
  {
    assert a[..|c|] == a[..|b|][..|c|];
  }

  // Walking only ".." from the root stays at the root.
  lemma ParentTraversalStopsAtRoot(root: Path, rel: Path)
    requires IsCanonicalPath(root)
    requires forall i :: 0 <= i < |rel| ==> rel[i] == ".."
    ensures ResolveConfined(root, root, rel) == root
  {
    ParentTraversalStopsAtRootLoop(root, rel, 0);
  }

  lemma ParentTraversalStopsAtRootLoop(root: Path, rel: Path, idx: nat)
    requires IsCanonicalPath(root)
    requires idx <= |rel|
    requires forall i :: 0 <= i < |rel| ==> rel[i] == ".."
    ensures ResolveConfinedLoop(root, root, rel, idx) == root
    decreases |rel| - idx
  {
    if idx < |rel| {
      assert NormalizeStep(root, |root|, rel[idx]) == root;
      ParentTraversalStopsAtRootLoop(root, rel, idx + 1);
    }
  }

  // Two forks in a row stay inside, and never above, the grandparent's namespace and rights.
  lemma RforkChainIsConfined(
    grandparent: VProcess, childPid: nat, childRel: Path, childCap: Capability, childNomnt: bool,
    grandchildPid: nat, grandchildRel: Path, grandchildCap: Capability, grandchildNomnt: bool,
    authorityGen: nat)
    requires ValidProcess(grandparent, authorityGen)
    requires IsWalkablePath(childRel)
    requires IsWalkablePath(grandchildRel)
    ensures var child := RforkProcess(grandparent, childPid, childRel, childCap, childNomnt, authorityGen);
      var grandchild := RforkProcess(child, grandchildPid, grandchildRel, grandchildCap, grandchildNomnt, authorityGen);
      HasPrefix(grandchild.nsRoot, grandparent.nsRoot) &&
      CapSubset(grandchild.cap, grandparent.cap) &&
      (grandparent.nomnt ==> grandchild.nomnt && !grandchild.cap.canMount) &&
      grandchild.policyGen == grandparent.policyGen &&
      grandchild.principal == grandparent.principal
  {
    var child := RforkProcess(grandparent, childPid, childRel, childCap, childNomnt, authorityGen);
    var grandchild := RforkProcess(child, grandchildPid, grandchildRel, grandchildCap, grandchildNomnt, authorityGen);
    PrefixTransitive(grandchild.nsRoot, child.nsRoot, grandparent.nsRoot);
  }

  // A process holding a policy generation older than the kernel's opens and mounts nothing.
  lemma StalePolicyIsRevoked(
    k: KernelState, p: VProcess, currentDir: Path, relTarget: Path,
    needRead: bool, needWrite: bool, needExec: bool, mountPointRel: Path)
    requires ValidKernel(k)
    requires ValidProcess(p, k.authorityGen)
    requires p.policyGen < k.authorityGen
    requires IsCanonicalPath(currentDir)
    requires HasPrefix(currentDir, p.nsRoot)
    requires IsWalkablePath(relTarget)
    requires IsWalkablePath(mountPointRel)
    ensures MediatedOpen(k, p, currentDir, relTarget, needRead, needWrite, needExec).0 != Allow
    ensures MediatedMount(k, p, mountPointRel).0 != Allow
  {
  }

  // Bumping the generation revokes every process admitted before the bump.
  lemma BumpRevokesEveryEarlierProcess(
    k: KernelState, nextGen: nat, p: VProcess, currentDir: Path, relTarget: Path,
    needRead: bool, needWrite: bool, needExec: bool, mountPointRel: Path)
    requires ValidKernel(k)
    requires nextGen > k.authorityGen
    requires ValidProcess(p, k.authorityGen)
    requires IsCanonicalPath(currentDir)
    requires HasPrefix(currentDir, p.nsRoot)
    requires IsWalkablePath(relTarget)
    requires IsWalkablePath(mountPointRel)
    ensures var k2 := BumpPolicyGeneration(k, nextGen);
      ValidProcess(p, k2.authorityGen) &&
      MediatedOpen(k2, p, currentDir, relTarget, needRead, needWrite, needExec).0 != Allow &&
      MediatedMount(k2, p, mountPointRel).0 != Allow
  {
  }

  // A dead process opens and mounts nothing.
  lemma DeadProcessIsInert(
    k: KernelState, p: VProcess, currentDir: Path, relTarget: Path,
    needRead: bool, needWrite: bool, needExec: bool, mountPointRel: Path)
    requires ValidKernel(k)
    requires ValidProcess(p, k.authorityGen)
    requires !p.alive
    requires IsCanonicalPath(currentDir)
    requires HasPrefix(currentDir, p.nsRoot)
    requires IsWalkablePath(relTarget)
    requires IsWalkablePath(mountPointRel)
    ensures MediatedOpen(k, p, currentDir, relTarget, needRead, needWrite, needExec).0 != Allow
    ensures MediatedMount(k, p, mountPointRel).0 != Allow
  {
  }
}
