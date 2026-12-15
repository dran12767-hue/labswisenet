window.__gb = {
  app: function () { return nexacro.getApplication(); },
  ready: function () {
    try { var a = nexacro.getApplication(); return !!(a && a.mainframe && a.gvLoginFrame && a.gvLoginFrame.form && a.gvLoginFrame.form.divLogin); }
    catch (e) { return false; }
  },
  loggedIn: function () {
    var a = this.app();
    return !!(a.gvLoginFrame && !a.gvLoginFrame.visible && a.gdsMenu && a.gdsMenu.rowcount > 0);
  },
  login: function (id, pw) {
    var f = this.app().gvLoginFrame.form.divLogin.form;
    f.edtID.set_value(id); f.edtPw.set_value(pw);
    setTimeout(function () { f.btnLogin.click(); }, 0);
    return true;
  },
  work: function () {
    var wf = this.app().mainframe.HFrameSet.VFrameSet.WorkFrame;
    for (var i = 0; i < wf.all.length; i++) {
      var f = wf.all[i];
      if (f && f.name && f.name.indexOf('winCCP502') === 0 && f.form && f.form.divWork) return f.form;
    }
    return null;
  },
  openMenu: function () {
    if (this.work()) return 'open';
    var l = this.app().mainframe.HFrameSet.LeftFrame.form;
    var sets = [l.dsLeftMenu, this.app().gdsMenu];
    for (var k = 0; k < sets.length; k++) {
      var ds = sets[k]; if (!ds) continue;
      var r = ds.findRow('menu_id', 'CCP502');
      if (r >= 0) { l.fnFormOpen(ds, r); return 'opened'; }
    }
    return 'nomenu';
  },
  pop: function () {
    var p = nexacro.getPopupFrames();
    for (var i = 0; i < p.length; i++) if (p[i].form && p[i].form.name === 'frmPop' && p[i].form.btnSaveUpload) return p[i].form;
    return null;
  },
  openPop: function () {
    if (this.pop()) return true;
    var w = this.work(); if (!w) return false;
    w.divWork.form.divGridList2.form.btnImport.click();
    return true;
  },
  pickFile: function () { this.pop().btnImport.click(); return true; },
  rows: function () { var p = this.pop(); return p ? p.dsList.getRowCount() : -1; },
  verify: function () { var p = this.pop(); setTimeout(function () { p.btnSaveUpload.click(); }, 0); return true; },
  results: function () {
    var p = this.pop(); if (!p) return [];
    var ds = p.dsList, out = [];
    for (var i = 0; i < ds.getRowCount(); i++) { var r = ds.getColumn(i, 'result'); if (r) out.push((i + 1) + '행: ' + r); }
    return out;
  },
  closePop: function () { var p = this.pop(); if (p) p.btnClose.click(); return true; }
};
true
