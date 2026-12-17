// PDF 시안을 열어 CMYK 일러스트레이터 파일로 저장 (QR 명함 만들기가 %SRC%, %DST% 를 채워서 실행)
(function () {
    var oldLevel = app.userInteractionLevel, doc = null;
    app.userInteractionLevel = UserInteractionLevel.DONTDISPLAYALERTS;
    try {
        var po = app.preferences.PDFFileOptions, oldBox = po.pDFCropToBox, oldPage = po.pageToOpen;
        po.pDFCropToBox = PDFBoxType.PDFMEDIABOX; po.pageToOpen = 1;
        try { doc = app.open(new File("%SRC%")); } finally { po.pDFCropToBox = oldBox; po.pageToOpen = oldPage; }
        // 무채색은 4도 검정이 아니라 먹(K) 한 색으로, 재단선은 M100으로 바꾸기 위해 미리 기록
        var items = doc.pathItems, n = items.length, k = [], i, c, lo, hi;
        for (i = 0; i < n; i++) {
            k[i] = -1;
            if (!items[i].filled || items[i].fillColor.typename != "RGBColor") continue;
            c = items[i].fillColor;
            lo = Math.min(c.red, c.green, c.blue); hi = Math.max(c.red, c.green, c.blue);
            if (hi - lo <= 3) k[i] = hi <= 40 ? 100 : Math.round((1 - hi / 255) * 100);
        }
        if (doc.documentColorSpace != DocumentColorSpace.CMYK) { app.activeDocument = doc; app.executeMenuCommand("doc-color-cmyk"); }
        if (doc.documentColorSpace != DocumentColorSpace.CMYK) throw new Error("CMYK convert failed");
        if (items.length != n) throw new Error("item count changed");
        for (i = 0; i < n; i++) {
            if (k[i] >= 0) { c = new CMYKColor(); c.cyan = c.magenta = c.yellow = 0; c.black = k[i]; items[i].fillColor = c; }
            if (items[i].stroked) { c = new CMYKColor(); c.cyan = c.yellow = c.black = 0; c.magenta = 100; items[i].strokeColor = c; }
        }
        var o = new IllustratorSaveOptions();
        o.compatibility = Compatibility.ILLUSTRATOR16;   // CS6 이상에서 열림
        o.pdfCompatible = true; o.embedLinkedFiles = true; o.compressed = true;
        doc.saveAs(new File("%DST%"), o);
        doc.close(SaveOptions.DONOTSAVECHANGES); doc = null;
        return "OK";
    } catch (e) {
        if (doc) try { doc.close(SaveOptions.DONOTSAVECHANGES); } catch (x) { }
        return "ERR " + e.message + " (" + e.line + ")";
    } finally { app.userInteractionLevel = oldLevel; }
})();
