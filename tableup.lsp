;;; TABLEUP — tabele AutoCAD LT 2024+ / pełnego AutoCAD połączone z Excelem
;;;
;;;   TU / TABLEUP  zaznaczona jedna tabela -> okno tej tabeli
;;;                  nic nie zaznaczone       -> panel z listą tabel (osobne okno TableUp.exe --panel obok CAD)
;;;   TABLEUPPANEL  panel z listą tabel (⟳, pokaż, aktualizuj wszystko, edytor)
;;;   TABLEUPEDIT   duże okno na zaznaczonej tabeli, bez zaznaczenia — z listą wszystkich połączonych tabel
;;;   TABLEUPALL    odśwież wszystkie połączone tabele, bez okna
;;;   TABLEUPSEL    odśwież zaznaczone tabele, bez okna
;;;   TABLEUPNEW    nowa tabela z Excela
;;;   TABLEUPRELINK zmiana lokalizacji pliku Excel
;;;   TABLEUPOPEN   plik Excel zaznaczonej tabeli, na jej arkuszu i zakresie
;;;   TABLEUPPANELDO  (wewnętrzna) prośba z panelu — panel wpisuje ją do linii poleceń
;;;
;;; Każde połączenie to zwykłe łącze DATALINK AutoCAD — rysunek działa też na komputerze bez tego programu
;;; (Menedżer łączy danych, DATALINKUPDATE). Nasz program dodaje okno, podgląd i szybkie odświeżanie:
;;;   - odświeżenie danych: zapis tylko zmienionych wartości, format tabeli zostaje
;;;   - nowe połączenie: nowe łącze DATALINK; tabela standardowym -TABLE (format z Excela) po "Wstaw"
;;;   - zmiana pliku/arkusza/zakresu: nowe łącze + nowa tabela w tym samym miejscu i warstwie
;;;     (AutoCAD nie przyjmuje zmiany źródła w istniejącym łączu)
;;; Stare tabele z wersji 0.1 (tylko XDATA "TABLEUP", bez DATALINK) nadal są odświeżane.

(vl-load-com)

;; ścieżka do programu z oknem: instalacja (dwuklik na TableUp.exe -> %LOCALAPPDATA%\TABLEUP)
(setq *tup-exe* (strcat (getenv "LOCALAPPDATA") "\\TABLEUP\\TableUp.exe"))

;; ---------- pomocnicze ----------

(defun tup:split (s sep / p l)
  (while (setq p (vl-string-search sep s))
    (setq l (cons (substr s 1 p) l)
          s (substr s (+ p 1 (strlen sep)))))
  (reverse (cons s l)))

(defun tup:join (l sep / s)
  (setq s (car l))
  (foreach x (cdr l) (setq s (strcat s sep x)))
  s)

(defun tup:q (s) (strcat "\"" s "\""))

(defun tup:open (fn mode / fh)
  ;; LT 2024+ zna kodowanie w (open); starsze wersje — zwykłe otwarcie
  (setq fh (vl-catch-all-apply 'open (list fn mode "utf8")))
  (if (vl-catch-all-error-p fh) (open fn mode) fh))

(defun tup:tmp (name) (strcat (getenv "TEMP") "\\" name))

;; uruchamia TableUp.exe i czeka na zakończenie
;; zawartość pliku tekstowego (pierwsza linia) albo nil
(defun tup:readfirst (fn / fh l)
  (if (and (findfile fn) (setq fh (vl-catch-all-apply 'open (list fn "r"))) (not (vl-catch-all-error-p fh)))
    (progn (setq l (read-line fh)) (close fh) l)))

;; ---------- teksty dla użytkownika (pl / en) ----------
;; (tup:t 'klucz)            — tekst w języku użytkownika
;; (tup:tf 'klucz (list a b)) — tekst z parametrami: {0} = a, {1} = b (tekst albo liczba)
;; Wiersz tabeli: (klucz polski angielski). Zasady:
;;   - angielski tylko ASCII (proste cudzysłowy, "-", "..."), bez odmiany przez liczbę ("Changed cells: 5");
;;   - znak { tylko jako początek parametru {0}..{9}, te same parametry w obu językach;
;;   - tup:t i tup:tf same wołają tup:fixlit — tekstu z tabeli nie przepuszczać przez nią drugi raz.
;; Nie tłumaczymy: dziennika (tup:log), nazw komend, plików wymiany z TableUp.exe, TUPBENCH.

;; Wybór języka: nil = zawsze polski (tłumaczenie programu jeszcze niepełne), T = według plików language*.txt.
;; Włączać razem z Lang.ChoiceEnabled w src\TableUp\Lang.cs.
(setq *tup-langchoice* nil)

(setq *tup-texts* '(
  (err            "\nBłąd: {0}"
                  "\nError: {0}")
  (noprogram      "Nie znaleziono programu:\n{0}"
                  "Program not found:\n{0}")
  (cellsfailed    "\n  Uwaga: nie udało się zapisać {0} komórek."
                  "\n  Warning: cells not saved: {0}.")
  (linkname       "Łącze TABLEUP"
                  "TableUp link")
  (recreatefailed "\n  nie udało się utworzyć tabeli dla „{0}” (sprawdź plik i zakres)"
                  "\n  could not create the table for \"{0}\" (check the file and range)")
  (itemfailed     "błąd"
                  "error")
  (saved          "\nZapisano: {0}, zmienionych komórek: {1}"
                  "\nSaved: {0}, changed cells: {1}")
  (savedrecreated ", tabel utworzonych od nowa (zmiana zakresu/pliku): {0}"
                  ", recreated tables (range/file changed): {0}")
  (savederrors    ", błędy: {0}"
                  ", errors: {0}")
  (linksdeleted   "\nUsunięto łączy DATALINK bez tabeli: {0}"
                  "\nUnused data links deleted: {0}")
  (removed        "\nUsunięto / odłączono: {0}"
                  "\nDeleted / unlinked: {0}")
  (insertpoint    "\nPunkt wstawienia tabeli „{0}”: "
                  "\nInsertion point for table \"{0}\": ")
  (inserted       "\nTabela wstawiona."
                  "\nTable inserted.")
  (insertfailed   "\nNie udało się wstawić tabeli (sprawdź plik Excel i zakres)."
                  "\nCould not insert the table (check the Excel file and range).")
  (winopen        "\nOkno TABLEUP otwarte..."
                  "\nTableUp window open...")
  (zoomed         "\nTabela pokazana. <Enter> = wróć do okna TABLEUP, Esc = koniec: "
                  "\nTable shown. <Enter> = back to the TableUp window, Esc = exit: ")
  (winnoreply     "\nBrak odpowiedzi z okna TABLEUP."
                  "\nNo response from the TableUp window.")
  (panelopen      "\nPanel TABLEUP otwarty."
                  "\nTableUp panel open.")
  (picktables     "\nWskaż tabele do aktualizacji: "
                  "\nSelect tables to update: ")
  (picktable      "\nWskaż tabelę: "
                  "\nSelect a table: ")
  (nopick         "\nNie wskazano tabeli."
                  "\nNo table selected.")
  (notlinked      "\nTa tabela nie jest połączona z Excelem."
                  "\nThis table is not linked to Excel.")
  (openexcel      "\nOtwieranie w Excelu..."
                  "\nOpening in Excel...")
  (selnotlinked   "\nZaznaczone tabele nie są połączone z Excelem."
                  "\nThe selected tables are not linked to Excel.")
  (nolinked       "\nBrak tabel połączonych z Excelem."
                  "\nNo tables linked to Excel.")
  (updating       "\nOdświeżanie tabel: {0}..."
                  "\nUpdating tables: {0}...")
  (updatingsel    "\nOdświeżanie tabel zaznaczonych: {0}..."
                  "\nUpdating selected tables: {0}...")
  (exenoreply     "\nBrak odpowiedzi z TableUp.exe."
                  "\nNo response from TableUp.exe.")
  (ribbonltonly   "\nTABLEUPRIBBON jest dla AutoCAD LT. W pełnym AutoCAD kartę TABLEUP tworzy wtyczka (wariant „Wbudowany”)."
                  "\nTABLEUPRIBBON is for AutoCAD LT. In full AutoCAD the TableUp tab comes from the plug-in (\"Built into AutoCAD\" option).")
  (nocuix         "\nNie znaleziono pliku TABLEUP_LT.cuix — zainstaluj TABLEUP ponownie (cały folder z instalatorem)."
                  "\nFile TABLEUP_LT.cuix not found - install TableUp again (use the whole installer folder).")
  (tabfailed      "\nNie udało się wczytać karty TABLEUP: {0}"
                  "\nCould not load the TableUp tab: {0}")
  (tabloaded      "\nKarta TABLEUP wczytana ponownie w bieżącym obszarze roboczym."
                  "\nTableUp tab reloaded in the current workspace.")
  (loaded         "\nTABLEUP wczytany. Komendy: {0} (= TABLEUP), TABLEUPALL"
                  "\nTableUp loaded. Commands: {0} (= TABLEUP), TABLEUPALL")
))

;; "pl" / "en" z pliku w folderze instalacji; brak pliku albo inne słowo (np. "auto") -> nil
(defun tup:langfile (name / s)
  (setq s (tup:readfirst (strcat (getenv "LOCALAPPDATA") "\\TABLEUP\\" name)))
  (if s (car (member (strcase (vl-string-trim " \t\r\n" s) T) '("pl" "en")))))

;; language.txt — wybór użytkownika (pl / en / auto), language_auto.txt — język ustalony przez instalator albo ustawienia ⚙
(defun tup:picklang ()
  (cond
    ((not *tup-langchoice*) "pl")
    ((tup:langfile "language.txt"))
    ((tup:langfile "language_auto.txt"))
    (T "en")))

(setq *tup-lang* (tup:picklang))

;; surowy literał z tabeli, bez tup:fixlit — wprost tylko dla nazwy łącza (tup:uniqname)
(defun tup:rawtext (key / row)
  (setq row (cdr (assoc key *tup-texts*)))
  (cond ((null row) (vl-symbol-name key))
        ((= *tup-lang* "en") (cadr row))
        (T (car row))))

(defun tup:t (key) (tup:fixlit (tup:rawtext key)))

;; Parametry wstawiane po tup:fixlit: to dane (nazwy, komunikaty CAD), już w kodowaniu rysunku.
;; Wstawiony tekst nie jest przeglądany drugi raz — nazwa ze znakiem { niczego nie psuje.
(defun tup:tf (key args / s r p)
  (setq s (tup:t key) r "")
  (while (setq p (vl-string-search "{" s))
    (setq r (strcat r (substr s 1 p) (tup:str (nth (atoi (substr s (+ p 2) 1)) args)))
          s (substr s (+ p 4))))
  (strcat r s))

;; Uruchamia TableUp.exe i czeka na wynik (plik out).
;;  --owner : uchwyt okna AutoCAD -> nasze okno jest nad nim, gdy CAD na wierzchu
;;  --alive : program co sekundę zapisuje "puls"; czekamy, dopóki puls żyje (Esc nie przerywa czekania)
;; Zawsze startapp + czekanie w pętli DELAY — także w pełnym AutoCAD, gdzie jest WScript.Shell:
;; Run z czekaniem na koniec procesu blokuje CAD, a program po "Zapisz" (2+ tabele) żyje dalej
;; z paskiem postępu i czeka na "done" od LISP -> wzajemne czekanie 3 min.
(defun tup:run (args out / r hwnd alive n last same echo mutt *error*)
  ;; przy przerwaniu (Esc / błąd) zawsze przywróć komunikaty w linii poleceń
  (defun *error* (msg)
    (if mutt (setvar "NOMUTT" mutt))
    (if echo (setvar "CMDECHO" echo))
    (if (and msg (not (wcmatch (strcase msg) "*BREAK*,*CANCEL*,*ANULUJ*,*PRZERW*"))) (princ (tup:tf 'err (list msg))))
    (princ))
  (if (findfile out) (vl-file-delete out))
  (setq alive (tup:tmp "tableup_alive.txt"))
  (if (findfile alive) (vl-file-delete alive))
  (setq hwnd (vl-catch-all-apply '(lambda () (vla-get-HWND (vlax-get-acad-object)))))
  (if (and hwnd (not (vl-catch-all-error-p hwnd)))
    (setq args (strcat args " --owner " (itoa hwnd))))
  (setq args (strcat args " --alive " (tup:q alive) " --progress " (tup:q (tup:tmp "tableup_progress.txt"))))
  ;; 1.5: motyw CAD (okno "jak w AutoCAD") i nazwa rysunku
  (setq args (strcat args " --cadtheme " (itoa (getvar "COLORTHEME")) " --dwgname " (tup:q (tup:hexf (getvar "DWGNAME")))))
  (if (not (findfile *tup-exe*))
    (progn (alert (tup:tf 'noprogram (list *tup-exe*))) nil)
    (progn
      (startapp *tup-exe* args)
      ;; czekanie na wynik, póki program żyje; bez "_.DELAY Podaj opóźnienie..." w linii poleceń
      (setq echo (getvar "CMDECHO") mutt (getvar "NOMUTT"))
      (setvar "CMDECHO" 0)
      (setvar "NOMUTT" 1)
      (setq n 0 same 0)
      (while (and (not (findfile out))
                  (< same 60)                       ; ~15 s bez pulsu = program nie żyje
                  (< n 28800))                      ; awaryjnie 2 h
        ;; command-s (nie command!): "command" w vl-catch-all-apply = błąd "zły porządek funkcji" i koniec komendy
        (vl-catch-all-apply 'command-s (list "_.DELAY" 250))   ; Esc nie przerywa czekania
        (setq r (tup:readfirst alive))
        (if (and r (/= r last)) (setq same 0 last r) (setq same (1+ same)))
        (setq n (1+ n)))
      (setvar "NOMUTT" mutt)
      (setvar "CMDECHO" echo)
      (tup:log (strcat "uruchomienie okna: startapp, czekanie " (itoa n) " x 250 ms"))
      (findfile out))))

;; plik wynikowy -> lista bloków; blok = lista linii, linia = lista pól
(defun tup:read (fn / fh line blocks cur)
  (setq fh (tup:open fn "r"))
  (while (setq line (read-line fh))
    (setq line (tup:split line "\t"))
    (cond
      ((= (car line) "BEGIN") (setq cur (list line)))
      ((= (car line) "END") (setq blocks (cons (reverse cur) blocks) cur nil))
      (T (setq cur (cons line cur)))))
  (close fh)
  (reverse blocks))

(defun tup:get (blk key) (cdr (assoc key blk)))
(defun tup:all (blk key) (vl-remove-if-not '(lambda (l) (= (car l) key)) blk))

;; ---------- powiązanie tabeli ----------

;; XDATA aplikacji -> ((kod . wartość) ...) bez 1001. Przez vla: entget tabeli to cały DXF (setki tysięcy pozycji,
;; ~10 ms na tabelę) — przy liście dla panelu po każdej komendzie CAD wyraźnie zwalniał. entget tylko zapasowo (konsola bez vla).
(defun tup:xdata (en app / r typ val)
  (setq r (vl-catch-all-apply
            '(lambda ()
               (vla-GetXData (vlax-ename->vla-object en) app 'typ 'val)
               (if typ (mapcar '(lambda (c v) (cons c (vlax-variant-value v)))
                               (vlax-safearray->list typ) (vlax-safearray->list val))))))
  (if (vl-catch-all-error-p r)
    (cdr (cadr (assoc -3 (entget en (list app)))))
    (cdr r)))

;; uchwyt obiektu bez entget (jak wyżej)
(defun tup:handle (en / h)
  (setq h (vl-catch-all-apply '(lambda () (vla-get-Handle (vlax-ename->vla-object en)))))
  (if (vl-catch-all-error-p h) (cdr (assoc 5 (entget en))) h))

;; XDATA -> (plik rel arkusz zakres nazwa) albo nil ("-" = puste pole)
(defun tup:getlink (en / x)
  (setq x (tup:xdata en "TABLEUP"))
  (if x
    (progn
      (setq x (mapcar '(lambda (p) (if (= (cdr p) "-") "" (cdr p))) x))
      (if (< (length x) 5) (append x '("")) x))))

;; Uwaga: NIE entmod — entmod przepisuje całą tabelę przez DXF i gubi marginesy komórek.
;; SetXData zmienia tylko XDATA.
(defun tup:setlink (en file rel sheet rng name / vals)
  (regapp "TABLEUP")
  (setq vals (mapcar '(lambda (s) (if (or (null s) (= s "")) "-" s)) (list file rel sheet rng name)))
  (vla-SetXData (vlax-ename->vla-object en)
    (vlax-make-variant (vlax-safearray-fill (vlax-make-safearray vlax-vbInteger '(0 . 5)) '(1001 1000 1000 1000 1000 1000)))
    (vlax-make-variant (vlax-safearray-fill (vlax-make-safearray vlax-vbVariant '(0 . 5)) (cons "TABLEUP" vals)))))

;; odcisk danych Excela zapisanych ostatnio w tabeli (XDATA "TABLEUP_H") — okno porównuje go z Excelem
(defun tup:gethash (en)
  (cdr (assoc 1000 (tup:xdata en "TABLEUP_H"))))

(defun tup:sethash (en h)
  (if (and en h (/= h ""))
    (progn
      (regapp "TABLEUP_H")
      (vl-catch-all-apply 'vla-SetXData
        (list (vlax-ename->vla-object en)
              (vlax-make-variant (vlax-safearray-fill (vlax-make-safearray vlax-vbInteger '(0 . 1)) '(1001 1000)))
              (vlax-make-variant (vlax-safearray-fill (vlax-make-safearray vlax-vbVariant '(0 . 1)) (list "TABLEUP_H" h))))))))

;; treść tabeli bez odcisku -> plik (okno porówna ją z Excelem): uchwyt SIZE w k / uchwyt w k tekst
(defun tup:dumpcells (fh en / tb h nr nc r c s)
  (setq tb (vlax-ename->vla-object en)
        h (cdr (assoc 5 (entget en)))
        nr (vla-get-Rows tb) nc (vla-get-Columns tb))
  (write-line (tup:join (list h "SIZE" (itoa nr) (itoa nc)) "\t") fh)
  (setq r 0)
  (while (< r nr)
    (setq c 0)
    (while (< c nc)
      (setq s (tup:try 'vla-GetText (list tb r c)))
      (if (and s (/= (setq s (tup:content s)) ""))
        ;; tup:hexf: treść komórki tabeli (z Excela) może mieć nie-ASCII litery — ten sam mechanizm co NAME/FILE/REL/SHEET,
        ;; kierunek LISP -> exe (Hex.Decode w Links.ReadCells)
        (write-line (tup:join (list h (itoa r) (itoa c) (tup:hexf s)) "\t") fh))
      (setq c (1+ c)))
    (setq r (1+ r))))

;; wpis słownika ACAD_DATALINK: 360 (zwykle) albo 350 — oba to łącze, gdy obiekt jest DATALINK
(defun tup:dlentry (p)
  (and (member (car p) '(350 360)) (cdr p) (entget (cdr p)) (= (cdr (assoc 0 (entget (cdr p)))) "DATALINK")))

;; nil -> "", liczba -> tekst (pola listy dla panelu)
(defun tup:str (x) (cond ((null x) "") ((= (type x) 'STR) x) (T (vl-princ-to-string x))))

;; DATALINK tabeli -> (plik rel arkusz zakres nazwa) albo nil
(defun tup:datalink (en / d hit name key s p)
  (setq d (dictsearch (namedobjdict) "ACAD_DATALINK"))
  (foreach p d
    (if (= (car p) 3) (setq key (cdr p)))
    (if (and (not hit) (tup:dlentry p) (member (cons 330 en) (entget (cdr p))))
      (setq hit (cdr (assoc 302 (entget (cdr p)))) name key)))
  (if hit
    (progn
      ;; ".\05 Zestawienia\plik.xlsx!Arkusz!a1:l160" — arkusz i zakres to dwa ostatnie pola
      (setq p (tup:split hit "!"))
      (if (>= (length p) 3)
        (list ""
              (tup:join (reverse (cddr (reverse p))) "!")
              (cadr (reverse p))
              (strcase (last p))
              (if name name ""))))))

;; powiązanie tabeli: najpierw nasze XDATA, potem DATALINK
(defun tup:link (en) (cond ((tup:getlink en)) ((tup:datalink en))))

;; ---------- zapis do tabeli ----------

;; prefiks formatowania MText z istniejącego tekstu, np. "{\fArial|b0|i0|c0;400.0}" -> "\fArial|b0|i0|c0;"
(defun tup:prefix (s / pre ch p go)
  (setq pre "")
  (if (and s (> (strlen s) 0))
    (progn
      (if (= (substr s 1 1) "{") (setq s (substr s 2)))
      (setq go T)
      (while (and go (> (strlen s) 1) (= (substr s 1 1) "\\"))
        (setq ch (substr s 2 1))
        (cond
          ((and (member ch '("f" "F" "H" "C" "c" "Q" "T" "W" "A"))
                (setq p (vl-string-search ";" s)))
           (setq pre (strcat pre (substr s 1 (1+ p))) s (substr s (+ p 2))))
          ((member ch '("L" "l" "O" "o" "K" "k"))
           (setq pre (strcat pre (substr s 1 2)) s (substr s 3)))
          (T (setq go nil))))))
  pre)

;; sama treść komórki: bez "{", kodów formatowania z początku i końcowego "}"
(defun tup:content (s / pre)
  (if (null s) (setq s ""))
  (setq pre (tup:prefix s))
  (if (= (substr s 1 1) "{") (setq s (substr s 2)))
  (setq s (substr s (1+ (strlen pre))))
  (if (and (> (strlen s) 0) (= (substr s (strlen s)) "}")) (setq s (substr s 1 (1- (strlen s)))))
  s)

;; tekst komórki wypełnionej przez DATALINK ma prawdziwą nową linię (LF), a z Excela przychodzi "\P" (MText) —
;; ten sam tekst; do porównania sprowadzamy LF do "\P" (inaczej każda taka komórka liczy się jako zmieniona)
(defun tup:lf2p (s / r i ch)
  (if (or (null s) (not (vl-string-search "\n" s)))
    s
    (progn
      (setq r "" i 1)
      (while (<= i (strlen s))
        (setq ch (substr s i 1)
              r (strcat r (cond ((= ch "\n") "\\P") ((= ch "\r") "") (T ch)))
              i (1+ i)))
      r)))

(defun tup:ismerged (tb r c / r1 r2 c1 c2 res)
  (setq res (vl-catch-all-apply 'vla-IsMergedCell (list tb r c 'r1 'r2 'c1 'c2)))
  (if (and (not (vl-catch-all-error-p res)) (= res :vlax-true)) (list r1 r2 c1 c2)))

;; dziennik diagnostyczny: %TEMP%\tableup_log.txt
(defun tup:log (s / fh)
  (if (setq fh (tup:open (tup:tmp "tableup_log.txt") "a"))
    (progn (write-line s fh) (close fh))))

(defun tup:try (f args / r)
  (setq r (vl-catch-all-apply f args))
  (if (vl-catch-all-error-p r) nil r))

;; marginesy komórki (góra lewo dół prawo) albo nil, jeśli LT nie udostępnia GetMargin
(defun tup:cellmargins (tb r c)
  (mapcar '(lambda (m) (tup:try 'vlax-invoke (list tb 'GetMargin r c m))) '(1 2 4 8)))

(defun tup:setcellmargins (tb r c lst)
  (mapcar '(lambda (m v) (if v (tup:try 'vlax-invoke (list tb 'SetMargin r c m v)))) '(1 2 4 8) lst))

;; blok z TableUp.exe -> tabela. Zwraca liczbę zmienionych komórek.
;; Zasada: zmieniamy tylko treść. Styl, marginesy, scalenia i blokady istniejących komórek zostają.
(defun tup:apply (tb blk isnew / size nr nc cr cc colpre r c txt old pre new changed m cur err
                                  hm vm st mg mg2 h th)
  (setq size (tup:get blk "SIZE")
        nr (atoi (car size)) nc (atoi (cadr size))
        changed 0 err 0
        h (vla-get-Handle tb))
  (tup:log (strcat "=== tabela " h "  " (tup:hexdec (car (tup:get blk "SHEET"))) " " (car (tup:get blk "RANGE"))))
  (setq hm (tup:try 'vla-get-HorzCellMargin (list tb))
        vm (tup:try 'vla-get-VertCellMargin (list tb)))
  (tup:log (strcat "marginesy tabeli przed: " (vl-prin1-to-string (list hm vm))))
  (vla-put-RegenerateTableSuppressed tb :vlax-true)
  ;; nowa tabela: bez stylowego tytułu i nagłówka — układ (scalenia) przychodzi z Excela
  (if isnew
    (progn
      (vl-catch-all-apply 'vla-put-TitleSuppressed (list tb :vlax-true))
      (vl-catch-all-apply 'vla-put-HeaderSuppressed (list tb :vlax-true))))
  ;; wiersze / kolumny — dodaj lub usuń na końcu
  (setq cr (vla-get-Rows tb) cc (vla-get-Columns tb))
  (tup:log (strcat "rozmiar: " (itoa cr) "x" (itoa cc) " -> " (itoa nr) "x" (itoa nc)))
  (if (< cr nr) (vl-catch-all-apply 'vla-InsertRows (list tb cr (vla-GetRowHeight tb (1- cr)) (- nr cr))))
  (if (> cr nr) (vl-catch-all-apply 'vla-DeleteRows (list tb nr (- cr nr))))
  (if (< cc nc) (vl-catch-all-apply 'vla-InsertColumns (list tb cc (vla-GetColumnWidth tb (1- cc)) (- nc cc))))
  (if (> cc nc) (vl-catch-all-apply 'vla-DeleteColumns (list tb nc (- cc nc))))
  ;; scalenia z Excela — tylko w nowej tabeli albo w nowo dodanych wierszach
  (foreach m (tup:all blk "MERGE")
    (setq m (mapcar 'atoi (cdr m)))   ; r1 c1 r2 c2
    (if (or isnew (>= (car m) cr))
      (progn
        (setq cur (tup:ismerged tb (car m) (cadr m)))
        (if (not (equal cur (list (car m) (caddr m) (cadr m) (cadddr m))))
          (progn
            (tup:log (strcat "scalenie " (vl-prin1-to-string m) " bylo " (vl-prin1-to-string cur)))
            (vl-catch-all-apply 'vla-MergeCells (list tb (car m) (caddr m) (cadr m) (cadddr m))))))))
  ;; teksty — format (czcionka itd.) zostaje z istniejącej komórki albo z komórki wyżej w kolumnie
  (foreach cell (tup:all blk "CELL")
    ;; tup:hexdec-cell: treść komórki z Excela może mieć nie-ASCII litery i znaki spoza strony kodowej
    ;; rysunku (np. "∅" — patrz CLAUDE.md "Nowa znalezisko A"), stąd osobna wersja z escape "\U+XXXX" dla
    ;; takich znaków zamiast zwykłej tup:hexdec (ta zostaje dla NAME/FILE/REL/SHEET, to nie MText)
    (setq r (atoi (nth 1 cell)) c (atoi (nth 2 cell)) txt (tup:hexdec-cell (if (nth 3 cell) (nth 3 cell) "")))
    (setq old (vla-GetText tb r c)
          pre (tup:prefix old))
    (if (= pre "") (setq pre (cdr (assoc c colpre))) (setq colpre (cons (cons c pre) colpre)))
    (setq new (if (and pre (/= pre "") (/= txt "")) (strcat "{" pre txt "}") txt))
    ;; porównujemy samą treść: AutoCAD zapisuje tekst tabel DATALINK bez końcowego "}"
    (if (/= (tup:lf2p (tup:content old)) txt)
      (progn
        (setq st (tup:try 'vla-GetCellState (list tb r c))
              mg (tup:cellmargins tb r c))
        (vl-catch-all-apply 'vla-SetCellState (list tb r c 0))   ; odblokuj na chwilę (DATALINK blokuje komórki)
        (if (vl-catch-all-error-p (vl-catch-all-apply 'vla-SetText (list tb r c new)))
          (setq err (1+ err))
          (setq changed (1+ changed)))
        (if st (vl-catch-all-apply 'vla-SetCellState (list tb r c st)))   ; przywróć blokadę
        (setq mg2 (tup:cellmargins tb r c))
        (if (not (equal mg mg2 1e-9))
          (progn
            (tup:log (strcat "komorka " (itoa r) "," (itoa c) " marginesy " (vl-prin1-to-string mg) " -> " (vl-prin1-to-string mg2) " (przywracam)"))
            (tup:setcellmargins tb r c mg)))
        (tup:log (strcat "zmiana " (itoa r) "," (itoa c) ": " old " -> " new)))))
  ;; nowa tabela: szerokości kolumn jak w Excelu (px Excela ~ 7 px na znak -> znaki * wysokość tekstu)
  (if isnew
    (progn
      (setq th (tup:try 'vla-GetTextHeight (list tb 1)))   ; 1 = wiersz danych
      (if (not th) (setq th 2.5))
      (foreach w (tup:all blk "COLW")
        (vl-catch-all-apply 'vla-SetColumnWidth
          (list tb (atoi (nth 1 w)) (max (* 2 th) (+ (* (/ (atof (nth 2 w)) 7.0) th 0.9) (* 2 th))))))))
  ;; marginesy całej tabeli — jak były
  (if (and hm (not (equal hm (tup:try 'vla-get-HorzCellMargin (list tb)) 1e-9)))
    (progn (tup:log "przywracam HorzCellMargin") (vl-catch-all-apply 'vla-put-HorzCellMargin (list tb hm))))
  (if (and vm (not (equal vm (tup:try 'vla-get-VertCellMargin (list tb)) 1e-9)))
    (progn (tup:log "przywracam VertCellMargin") (vl-catch-all-apply 'vla-put-VertCellMargin (list tb vm))))
  (vla-put-RegenerateTableSuppressed tb :vlax-false)
  (vla-Update tb)
  (tup:log (strcat "marginesy tabeli po: " (vl-prin1-to-string (list (tup:try 'vla-get-HorzCellMargin (list tb)) (tup:try 'vla-get-VertCellMargin (list tb))))
                    "  zmienionych: " (itoa changed) "  bledow: " (itoa err)))
  (if (> err 0) (princ (tup:tf 'cellsfailed (list err))))
  changed)

;; ---------- DATALINK (zgodność: tabele działają też bez naszego programu) ----------

;; słownik ACAD_DATALINK (tworzy, jeśli w rysunku jeszcze go nie ma)
(defun tup:dldict (/ d)
  (if (setq d (dictsearch (namedobjdict) "ACAD_DATALINK"))
    (cdr (assoc -1 d))
    (dictadd (namedobjdict) "ACAD_DATALINK" (entmakex '((0 . "DICTIONARY") (100 . "AcDbDictionary"))))))

;; nazwa (klucz słownika) łącza DATALINK
(defun tup:dlname (e / key res)
  (foreach p (dictsearch (namedobjdict) "ACAD_DATALINK")
    (if (= (car p) 3) (setq key (cdr p)))
    (if (and (tup:dlentry p) (eq (cdr p) e)) (setq res key)))
  res)

(defun tup:uniqname (name / n try)
  ;; tup:rawtext, nie tup:t: nazwy w słowniku na AutoCAD 2015 to prawdziwy UTF-8, literał ma zostać bez tup:fixlit
  (if (or (null name) (= name "")) (setq name (tup:rawtext 'linkname)))
  (setq try name n 1)
  (while (dictsearch (tup:dldict) try)
    (setq n (1+ n) try (strcat name " (" (itoa n) ")")))
  try)

;; ".\05 Zestawienia\plik.xlsx!Arkusz!a1:l160" — ścieżka względna od rysunku, jak zapisuje DATALINK
(defun tup:conn (file rel sheet rng / bs)
  (setq bs (chr 92))
  (strcat (cond ((and rel (/= rel "")) (if (= (substr rel 1 1) ".") rel (strcat "." bs rel)))
                (T file))
          "!" sheet "!" (strcase rng T)))

(defun tup:blkconn (blk)
  (tup:conn (tup:hexdec (car (tup:get blk "FILE"))) (tup:hexdec (car (tup:get blk "REL")))
             (tup:hexdec (car (tup:get blk "SHEET"))) (car (tup:get blk "RANGE"))))

;; nowy DATALINK. Daty 170-177 muszą być spójne (177 = dzień tygodnia), inaczej AutoCAD go odrzuca.
(defun tup:dlmake (name conn) (tup:dlmake2 name name conn))

;; desc — nazwa w opisie łącza (kod 301); inna niż klucz słownika, gdy łącze powstaje pod nazwą tymczasową
(defun tup:dlmake2 (name desc conn / e)
  (setq e (entmakex
    (list '(0 . "DATALINK") '(100 . "AcDbDataLink") '(1 . "AcExcel") '(300 . "")
          (cons 301 (strcat "TABLEUP\n" desc)) (cons 302 conn)
          '(90 . 2) '(91 . 68943873) '(92 . 1)
          '(170 . 2026) '(171 . 10) '(172 . 21) '(173 . 13) '(174 . 12) '(175 . 14) '(176 . 0) '(177 . 3)
          '(93 . 0) '(304 . "") '(94 . 0)
          '(305 . "CUSTOMDATA") '(1 . "DATAMAP_BEGIN") '(90 . 3)
          '(300 . "ACEXCEL_CONNECTION_STRING") '(301 . "DATAMAP_VALUE") '(93 . 2) '(90 . 4) (cons 1 conn)
          '(94 . 0) '(300 . "") '(302 . "") '(304 . "ACVALUE_END")
          '(300 . "ACEXCEL_SOURCEDATE") '(301 . "DATAMAP_VALUE") '(93 . 2) '(90 . 8) '(92 . 16)
          '(310 . "EA070A00030015000F000B000B000000") '(94 . 0) '(300 . "") '(302 . "") '(304 . "ACVALUE_END")
          '(300 . "ACEXCEL_UPDATEOPTIONS") '(301 . "DATAMAP_VALUE") '(93 . 2) '(90 . 1) '(91 . 68943873)
          '(94 . 0) '(300 . "") '(302 . "") '(304 . "ACVALUE_END") '(309 . "DATAMAP_END"))))
  (if e (dictadd (tup:dldict) name e))
  e)

;; zmiana źródła łącza BEZ tabeli (dla łącza z tabelą — tup:recreate). Zwraca ename łącza (nowe) albo nil.
;; NIE entmod: AutoCAD przy entmod DOPISUJE nowy kod 302 do starego (np. ".\stary.xlsx!A!a1:h18.\nowy.xlsx!A!a1:h17"),
;; okno pokazywało potem "nie znaleziono pliku" (rysunek kolegi, 2026-11-16). Łącze powstaje od nowa pod tą samą nazwą:
;; najpierw nowe pod nazwą tymczasową, potem stare usunięte i nazwa przeniesiona — przy błędzie stare zostaje.
(defun tup:dlsetconn (e conn / name tmp ne)
  (setq name (tup:dlname e))
  (cond
    ((or (null name) (tup:dlhastable e)) nil)
    ((setq ne (tup:dlmake2 (setq tmp (tup:uniqname "TUP_TMP")) name conn))
     (tup:deldatalink e)
     (dictrename (tup:dldict) tmp name)
     ne)))

(defun tup:dlrename (e new / old)
  (setq old (tup:dlname e))
  (if (and old new (/= new "") (/= new old) (not (dictsearch (tup:dldict) new)))
    (dictrename (tup:dldict) old new)))

;; usuwa łącze DATALINK
(defun tup:deldatalink (e / d key)
  (setq d (dictsearch (namedobjdict) "ACAD_DATALINK"))
  (foreach p d
    (if (= (car p) 3) (setq key (cdr p)))
    (if (and (tup:dlentry p) (eq (cdr p) e))
      (progn
        (dictremove (cdr (assoc -1 d)) key)
        (entdel e)))))

;; DATALINK podpięty do tabeli (ename) albo nil
(defun tup:tabledatalink (en / hit)
  (foreach p (dictsearch (namedobjdict) "ACAD_DATALINK")
    (if (and (not hit) (tup:dlentry p) (member (cons 330 en) (entget (cdr p))))
      (setq hit (cdr p))))
  hit)

;; czy łącze ma jakąś tabelę w rysunku
(defun tup:dlhastable (e)
  (vl-some '(lambda (q) (and (= (car q) 330) (entget (cdr q)) (= (cdr (assoc 0 (entget (cdr q)))) "ACAD_TABLE")))
           (entget e)))

;; DATALINK (ename) -> (plik rel arkusz zakres)
(defun tup:dlsource (e / s p)
  (setq s (cdr (assoc 302 (entget e))))
  (if (and s (>= (length (setq p (tup:split s "!"))) 3))
    (list "" (tup:join (reverse (cddr (reverse p))) "!") (cadr (reverse p)) (strcase (last p)))
    (list "" "" "" "")))

;; pierwsza tabela podpięta do łącza DATALINK (ename) albo nil
(defun tup:dltable (e)
  (cdr (vl-some '(lambda (q) (if (and (= (car q) 330) (entget (cdr q)) (= (cdr (assoc 0 (entget (cdr q)))) "ACAD_TABLE")) q))
                (entget e))))

;; wstawia standardową tabelę AutoCAD z łącza DATALINK (formatowanie z Excela robi AutoCAD); zwraca ename
;; Uwaga: zakres nie może przecinać scalonych komórek Excela — wtedy AutoCAD odrzuca łącze.
(defun tup:inserttable (name pt / d e)
  (if (setq d (dictsearch (tup:dldict) name))
    (progn
      (setq e (cdr (assoc -1 d)))
      ;; command-s: polecenie kończy się w całości przed powrotem (zwykłe command przy DATALINK kończy się dopiero po wyjściu z funkcji)
      ;; "_non" — bez lokalizacji obiektów (inaczej punkt "przyciąga" się do starej tabeli)
      (if (vl-catch-all-error-p (vl-catch-all-apply 'command-s (list "_.-TABLE" "_L" name "_non" pt)))
        (progn (command "_.-TABLE" "_L" name "_non" pt)
               (while (> (getvar "CMDACTIVE") 0) (command ""))))
      (tup:dltable e))))

;; Po odtworzeniu tabeli: wygląd ze starej tabeli — szerokości kolumn, wysokości wierszy,
;; marginesy tabeli i marginesy pojedynczych komórek (np. ręcznie ustawione 0.5).
;; Nowe wiersze / kolumny (gdy zakres urósł) dostają wygląd ostatniego starego wiersza / kolumny.
(defun tup:copyformat (oen nen / o n orows ocols nrows ncols r c sr sc hm vm v d)
  (setq o (vl-catch-all-apply 'vlax-ename->vla-object (list oen))
        n (vl-catch-all-apply 'vlax-ename->vla-object (list nen)))
  (if (and o n (not (vl-catch-all-error-p o)) (not (vl-catch-all-error-p n)))
    (progn
      (setq orows (vla-get-Rows o) ocols (vla-get-Columns o)
            nrows (vla-get-Rows n) ncols (vla-get-Columns n))
      (vla-put-RegenerateTableSuppressed n :vlax-true)
      (setq hm (tup:try 'vla-get-HorzCellMargin (list o))
            vm (tup:try 'vla-get-VertCellMargin (list o)))
      (if hm (vl-catch-all-apply 'vla-put-HorzCellMargin (list n hm)))
      (if vm (vl-catch-all-apply 'vla-put-VertCellMargin (list n vm)))
      (setq c 0)
      (repeat ncols
        (if (setq v (tup:try 'vla-GetColumnWidth (list o (min c (1- ocols)))))
          (vl-catch-all-apply 'vla-SetColumnWidth (list n c v)))
        (setq c (1+ c)))
      (setq r 0)
      (repeat nrows
        (setq sr (min r (1- orows)))
        (if (setq v (tup:try 'vla-GetRowHeight (list o sr)))
          (vl-catch-all-apply 'vla-SetRowHeight (list n r v)))
        ;; marginesy komórek — tylko te, które różnią się od marginesów tabeli
        (setq c 0)
        (repeat ncols
          (setq sc (min c (1- ocols)))
          (foreach m '(1 2 4 8)
            (setq d (if (member m '(2 8)) hm vm)
                  v (tup:try 'vlax-invoke (list o 'GetMargin sr sc m)))
            (if (and v d (not (equal v d 1e-9)))
              (vl-catch-all-apply 'vlax-invoke (list n 'SetMargin r c m v))))
          (setq c (1+ c)))
        (setq r (1+ r)))
      (vla-put-RegenerateTableSuppressed n :vlax-false)
      (vla-Update n))))

;; zmiana pliku/arkusza/zakresu tabeli z DATALINK: nowe łącze + nowa tabela w tym samym miejscu i warstwie
(defun tup:recreate (en name conn / ed ins lay olddl tmp tb o)
  (setq ed (entget en)
        ins (trans (cdr (assoc 10 ed)) 0 1)
        lay (cdr (assoc 8 ed))
        olddl (tup:tabledatalink en)
        tmp (tup:uniqname "TUP_TMP"))
  (if (and (tup:dlmake2 tmp name conn) (setq tb (tup:inserttable tmp ins)))
    (progn
      (if (setq o (vl-catch-all-apply 'vlax-ename->vla-object (list tb)))
        (if (not (vl-catch-all-error-p o)) (vl-catch-all-apply 'vla-put-Layer (list o lay))))
      (vl-catch-all-apply 'tup:copyformat (list en tb))
      (entdel en)
      (if olddl (tup:deldatalink olddl))
      (tup:dlrename (cdr (assoc -1 (dictsearch (tup:dldict) tmp))) name)
      tb)
    (progn
      (if (dictsearch (tup:dldict) tmp) (tup:deldatalink (cdr (assoc -1 (dictsearch (tup:dldict) tmp)))))
      (princ (tup:tf 'recreatefailed (list name)))
      nil)))

;; tabela zostaje jako zwykła tabela: bez naszego XDATA, bez DATALINK, komórki odblokowane
(defun tup:unlink (en / tb dl r c)
  (setq tb (vlax-ename->vla-object en))
  (vl-catch-all-apply 'vla-SetXData (list tb
    (vlax-make-variant (vlax-safearray-fill (vlax-make-safearray vlax-vbInteger '(0 . 0)) '(1001)))
    (vlax-make-variant (vlax-safearray-fill (vlax-make-safearray vlax-vbVariant '(0 . 0)) '("TABLEUP")))))
  (if (setq dl (tup:tabledatalink en)) (tup:deldatalink dl))
  (setq r 0)
  (repeat (vla-get-Rows tb)
    (setq c 0)
    (repeat (vla-get-Columns tb)
      (vl-catch-all-apply 'vla-SetCellState (list tb r c 0))
      (setq c (1+ c)))
    (setq r (1+ r))))

;; ---------- komendy ----------

(defun tup:dwgdir () (vl-string-right-trim "\\" (getvar "DWGPREFIX")))

;; stare tabele z wersji bez DATALINK (tylko nasze XDATA): zapis wartości + XDATA
(defun tup:store (en blk isnew / n)
  (setq n (tup:apply (vlax-ename->vla-object en) blk isnew))
  (tup:setlink en (tup:hexdec (car (tup:get blk "FILE"))) (tup:hexdec (car (tup:get blk "REL")))
                   (tup:hexdec (car (tup:get blk "SHEET"))) (car (tup:get blk "RANGE"))
                   (tup:hexdec (car (tup:get blk "NAME"))))
  n)

;; plik listy dla TableUp.exe; zwraca ((id . ename) ...)
;;   "1".."n" = tabele (z DATALINK albo starym XDATA), "d1".."dn" = łącza DATALINK bez tabeli
(defun tup:writelist (fn withfree / r t0)
  ;; duże okno: treść WSZYSTKICH tabel (także z odciskiem) — okno pokazuje, które komórki zmieniły się w Excelu
  (setq *tup-allcells* withfree t0 (getvar "MILLISECS"))
  (setq r (vl-catch-all-apply 'tup:writelist2 (list fn withfree (if withfree (tup:tmp "tableup_cells.txt")) nil)))
  (setq *tup-allcells* nil)
  (if withfree (tup:log (strcat "lista + komorki: " (itoa (- (getvar "MILLISECS") t0)) " ms")))
  (if (vl-catch-all-error-p r) (progn (tup:log (strcat "lista: " (vl-catch-all-error-message r))) (exit)))
  r)

;; cellsfn — plik z treścią tabel bez odcisku (nil = bez niego), header — pierwsza linia obu plików (panel: #DWG ...)
(defun tup:writelist2 (fn withfree cellsfn header / ss i en link fh tables src k name hash fc all lines r)
  (setq ss (ssget "_X" '((0 . "ACAD_TABLE"))) i 0)
  ;; wszystkie tabele rysunku — łącze "ma tabelę" sprawdzane bez entget tabel (patrz tup:xdata)
  (if ss (repeat (sslength ss) (setq all (cons (ssname ss i) all) i (1+ i))))
  (setq i 0)
  (if header (setq lines (list header)))
  ;; okno: treść tabel bez odcisku (porównanie z Excelem)
  (if (and cellsfn (setq fc (tup:open cellsfn "w")) header) (write-line header fc))
  ;; błąd przy jednej tabeli / łączu nie może zabrać całej listy (panel pokazałby "nie ma tabel") — do dziennika i dalej
  (if ss
    (repeat (sslength ss)
      (setq en (ssname ss i) i (1+ i))
      (setq r (vl-catch-all-apply
                '(lambda ()
                   (if (and (or (not *tup-only*) (member en *tup-only*))   ; TU z kilkoma zaznaczonymi: tylko one
                            (setq link (cond ((tup:datalink en)) ((tup:getlink en)))))
                     (progn
                       (setq hash (tup:gethash en))
                       (if (and fc (or *tup-allcells* (not hash))) (vl-catch-all-apply 'tup:dumpcells (list fc en)))
                       ;; nazwa/rel/arkusz kodowane jako hex (tup:hexenc) — mogą mieć nie-ASCII litery (patrz tup:codepage)
                       (setq lines (cons (tup:join (mapcar 'tup:str (list (itoa i) (tup:handle en) (tup:hexf (tup:str (nth 4 link)))
                                                                            (nth 0 link) (tup:hexf (tup:str (nth 1 link))) (tup:hexf (tup:str (nth 2 link))) (nth 3 link) "table"
                                                                            hash))
                                                    "\t")
                                         lines)
                             tables (cons (cons (itoa i) en) tables)))))))
      (if (vl-catch-all-error-p r) (tup:log (strcat "lista: tabela " (tup:str (tup:handle en)) ": " (vl-catch-all-error-message r))))))
  (if fc (close fc))
  (if withfree
    (progn
      (setq k 0 name nil)
      (foreach p (dictsearch (namedobjdict) "ACAD_DATALINK")
        (if (= (car p) 3) (setq name (cdr p)))
        (if (tup:dlentry p)
          (progn
            (setq r (vl-catch-all-apply
                      '(lambda ()
                         (if (and (not (vl-some '(lambda (q) (and (= (car q) 330) (member (cdr q) all))) (entget (cdr p))))
                                  (not (tup:dlhastable (cdr p))))   ; zapasowo: tabela poza listą (np. w bloku)
                           (progn
                             (setq k (1+ k) src (tup:dlsource (cdr p)))
                             (setq lines (cons (tup:join (mapcar 'tup:str (list (strcat "d" (itoa k)) (cdr (assoc 5 (entget (cdr p)))) (tup:hexf (tup:str name))
                                                                                  (nth 0 src) (tup:hexf (tup:str (nth 1 src))) (tup:hexf (tup:str (nth 2 src))) (nth 3 src) "orphan"))
                                                          "\t")
                                               lines)
                                   tables (cons (cons (strcat "d" (itoa k)) (cdr p)) tables)))))))
            (if (vl-catch-all-error-p r) (tup:log (strcat "lista: łącze " (tup:str name) ": " (vl-catch-all-error-message r)))))))))
  ;; plik zapisany na końcu w całości — panel nie przeczyta połowy listy
  (if (setq fh (tup:open fn "w"))
    (progn (foreach l (reverse lines) (write-line l fh)) (close fh))
    (tup:log (strcat "lista: nie można zapisać " fn)))
  tables)

;; wyniki z TableUp.exe -> rysunek; zwraca akcję ("zoom" id) / ("insert" id) / ("none" "") / nil
;; *tup-selh* — uchwyt tabeli / łącza, na którym okno ma się otworzyć ponownie (po "Zapisz" i "Wstaw")
;; postęp zapisu dla paska w TableUp.exe (CAD w pętli nie odświeża ekranu): "i \t z \t nazwa" albo "done"
(defun tup:progress (s / fh)
  (if (setq fh (tup:open (tup:tmp "tableup_progress.txt") "w"))
    (progn (write-line s fh) (close fh))))

(defun tup:applyall (out tables / doc ok bad n id en st action blocks newmap recmap e dl name src rems dels tb pt rec tid
                                    hash k results fh i total *error*)
  ;; błąd w połowie: pasek postępu znika, znacznik cofania zamknięty, panel LT dostaje "error" (inaczej czeka bez końca)
  (defun *error* (msg)
    (tup:progress "done")
    (vl-catch-all-apply 'vla-EndUndoMark (list doc))
    (tup:reqerror)
    (if (and msg (not (wcmatch (strcase msg) "*BREAK*,*CANCEL*,*ANULUJ*,*PRZERW*"))) (princ (tup:tf 'err (list msg))))
    (princ))
  (setq doc (vla-get-ActiveDocument (vlax-get-acad-object)) ok 0 bad 0 n 0 rec 0 i 0 *tup-selh* nil)
  (setq blocks (tup:read out)
        total (length (vl-remove-if '(lambda (b) (= (cadr (assoc "BEGIN" b)) "action")) blocks)))
  (vla-StartUndoMark doc)
  (foreach blk blocks
    (setq id (cadr (assoc "BEGIN" blk)) st (tup:get blk "STATUS")
          name (tup:hexdec (car (tup:get blk "NAME"))) src (= (car (tup:get blk "SRC")) "1")
          hash (car (tup:get blk "HASH")))
    (if (and (/= id "action") (> total 1))
      (progn
        ;; tup:hexf (nie tup:legacy/--legacy): to kierunek LISP -> exe, ten sam co reszta pól wysyłanych do exe —
        ;; Hex.Decode po stronie exe (ProgressWindow) już umie oba przypadki (Unicode LT i bajty starego AutoCAD)
        (tup:progress (strcat (itoa i) "\t" (itoa total) "\t" (tup:hexf (if name name ""))))
        (setq i (1+ i))))
    (cond
      ((= id "action") (setq action blk))
      ((/= (car st) "ok")
       (if (/= (car st) "cancel")
         (progn
           (setq bad (1+ bad))
           (princ (strcat "\n  " (if name name id) ": " (if (cadr st) (tup:hexdec (cadr st)) (tup:t 'itemfailed)))))))
      ;; nowe połączenie z okna -> nowy DATALINK (tabela dopiero po "Wstaw")
      ((= (substr id 1 1) "n")
       (if (setq e (tup:dlmake (tup:uniqname name) (tup:blkconn blk)))
         (setq newmap (cons (cons id e) newmap) ok (1+ ok))
         (setq bad (1+ bad))))
      ;; łącze bez tabeli
      ((= (substr id 1 1) "d")
       (if (setq e (cdr (assoc id tables)))
         (progn
           (if (and src (setq dl (tup:dlsetconn e (tup:blkconn blk))))
             ;; łącze powstało od nowa — dalej (Wstaw, ponowne otwarcie okna) już nowe
             (setq e dl tables (subst (cons id e) (assoc id tables) tables)))
           (tup:dlrename e name)
           (setq ok (1+ ok)))))
      ;; tabela
      ((setq en (cdr (assoc id tables)))
       (setq dl (tup:tabledatalink en))
       (cond
         ((and dl src)
          (if (setq tb (tup:recreate en (if (and name (/= name "")) name (tup:dlname dl)) (tup:blkconn blk)))
            (progn
              ;; tup:recreate (-TABLE _L) daje tylko świeżą tabelę + format (tup:copyformat) — treść komórek
              ;; wypełnia sam wbudowany silnik DATALINK AutoCAD, czytając Excel od siebie, OMIJAJĄC nasz kod.
              ;; Ten silnik ma własny, osobny błąd kodowania (np. znak średnicy "∅" wychodzi jako "Ř"/śmieć) —
              ;; nie naprawimy go, ale tup:apply zaraz nadpisze treść poprawnie (ten sam mechanizm co "Aktualizuj"),
              ;; więc użytkownik nie zobaczy złego znaku nawet przez chwilę (znalezione i sprawdzone 2026-11-26:
              ;; bez tego wywołania zły znak widać do następnego ręcznego "Aktualizuj").
              (tup:apply (vlax-ename->vla-object tb) blk nil)
              (setq rec (1+ rec) ok (1+ ok) recmap (cons (cons id tb) recmap))
              (tup:sethash tb hash)
              (setq results (cons (cons (cdr (assoc 5 (entget tb))) -1) results)))
            (setq bad (1+ bad))))
         (dl
          (tup:dlrename dl name)
          (setq k (tup:apply (vlax-ename->vla-object en) blk nil) n (+ n k) ok (1+ ok))
          (tup:sethash en hash)
          (setq results (cons (cons (cdr (assoc 5 (entget en))) k) results)))
         (T
          (setq k (tup:store en blk nil) n (+ n k) ok (1+ ok))
          (tup:sethash en hash)
          (setq results (cons (cons (cdr (assoc 5 (entget en))) k) results)))))))
  ;; wynik dla okna (po ponownym otwarciu: "✓ zaktualizowano · N") — zawsze świeży plik
  (if (findfile (tup:tmp "tableup_result.txt")) (vl-file-delete (tup:tmp "tableup_result.txt")))
  (if (and results (setq fh (tup:open (tup:tmp "tableup_result.txt") "w")))
    (progn
      (foreach r results (write-line (strcat (car r) "\t" (itoa (cdr r))) fh))
      (close fh)))
  ;; usuwanie
  (if action
    (progn
      (foreach d (tup:all action "DELETE")
        (if (setq e (cdr (assoc (cadr d) tables)))
          (progn (tup:deldatalink e) (setq dels (cons d dels)))))
      (foreach d (tup:all action "REMOVE")
        (if (setq e (cdr (assoc (cadr d) tables)))
          (progn
            (cond
              ((= (caddr d) "table")
               (if (setq dl (tup:tabledatalink e)) (tup:deldatalink dl))
               (entdel e))
              ((= (caddr d) "unlink") (tup:unlink e))
              ((= (caddr d) "link") (tup:deldatalink e)))
            (setq rems (cons d rems)))))))
  (vla-EndUndoMark doc)
  (tup:progress "done")
  (setq *tup-dirty* T)
  (if (> (+ ok bad) 0)
    (princ (strcat (tup:tf 'saved (list ok n))
                   (if (> rec 0) (tup:tf 'savedrecreated (list rec)) "")
                   (if (> bad 0) (tup:tf 'savederrors (list bad)) ""))))
  (if dels (princ (tup:tf 'linksdeleted (list (length dels)))))
  (if rems (princ (tup:tf 'removed (list (length rems)))))
  (setq action (if action (tup:get action "ACTION")))
  ;; na czym okno otworzy się ponownie: tabela (także nowa po zmianie zakresu) albo łącze
  (if (and action (setq tid (cadr action)) (/= tid ""))
    (progn
      (setq e (cond ((cdr (assoc tid recmap))) ((cdr (assoc tid newmap))) ((cdr (assoc tid tables)))))
      (if (and e (entget e)) (setq *tup-selh* (cdr (assoc 5 (entget e)))))))
  ;; wstawienie tabeli dla łącza bez tabeli albo nowego
  (if (and action (= (car action) "insert"))
    (progn
      (setq e (cond ((cdr (assoc (cadr action) newmap))) ((cdr (assoc (cadr action) tables)))))
      (if (and e (entget e) (setq pt (getpoint (tup:tf 'insertpoint (list (tup:dlname e))))))
        (if (setq tb (tup:inserttable (tup:dlname e) pt))
          (progn (setq *tup-selh* (cdr (assoc 5 (entget tb)))) (princ (tup:t 'inserted)))
          (princ (tup:t 'insertfailed))))))
  action)

;; id tabeli w liście -> ename
(defun tup:idof (en tables) (car (vl-some '(lambda (p) (if (eq (cdr p) en) (list (car p)))) tables)))

;; okno z listą
;;   selh      — uchwyt tabeli / łącza otwartego na starcie (nil = pierwsza tabela)
;;   collapsed — lista schowana (otwarcie na zaznaczonej tabeli)
;; "Zapisz" i "Wstaw" zamykają okno na chwilę: CAD zapisuje zmiany i od razu otwiera je ponownie.
;; *tup-start* — "new" / "relocate": akcja od razu po otwarciu okna (przyciski wstążki), tylko przy pierwszym otwarciu
(defun tup:listwin (selh collapsed / listfn out tables action en again r restore start)
  (setq again T)
  (while again
    (setq again nil
          listfn (tup:tmp "tableup_list.txt")
          out (tup:tmp "tableup_out.txt")
          tables (tup:writelist listfn T)
          start *tup-start*
          *tup-start* nil)
    (princ (tup:t 'winopen))
    (if (tup:run (strcat "--list " (tup:q listfn) " --out " (tup:q out) " --dwgdir " (tup:q (tup:hexf (tup:dwgdir)))
                          " --codepage " (itoa (tup:codepage))
                          (if (tup:oldlisp) " --legacy 1" "")
                          (if selh (strcat " --select-handle " (tup:q selh)) "")
                          (if collapsed " --collapsed 1" "")
                          (if restore " --restore 1" "")
                          (if start (strcat " --start " start) "")
                          " --cells " (tup:q (tup:tmp "tableup_cells.txt")))
                  out)
      (progn
        (setq action (tup:applyall out tables))
        (cond
          ((member (car action) '("apply" "insert"))
           (setq again T selh *tup-selh* restore T))
          ((= (car action) "zoom")
           (if (setq en (cdr (assoc (cadr action) tables)))
             (progn
               (command "_.ZOOM" "_O" en "")
               (sssetfirst nil (ssadd en))
               ;; Enter = wróć do okna na tej tabeli, Esc = koniec
               (setq r (vl-catch-all-apply 'getstring (list (tup:t 'zoomed))))
               (sssetfirst nil nil)
               (if (not (vl-catch-all-error-p r))
                 (setq again T selh (cdr (assoc 5 (entget en))) restore T)))))))
      (princ (tup:t 'winnoreply)))))

;; ---------- panel (osobne okno TableUp.exe --panel obok CAD; w pełnym AutoCAD z wtyczką panel jest w AutoCAD) ----------
;; Pliki w %TEMP% (tableup_ltpanel_*.txt): list / cells — lista tabel (1. linia: #DWG \t rysunek \t folder \t COLORTHEME),
;; req — prośba z panelu (rodzaj \t id \t argument \t rysunek), done — id \t start|done|other,
;; busy — 1 = trwa komenda / LISP (panel wtedy nic nie wysyła), on — puls panelu, show — pokaż panel.

(defun tup:pf (s) (tup:tmp (strcat "tableup_ltpanel_" s ".txt")))
(defun tup:dwgfull () (strcat (getvar "DWGPREFIX") (getvar "DWGNAME")))
(defun tup:panelon () (findfile (tup:pf "on")))

;; DWGPREFIX/DWGNAME ze ścieżkami polskich liter bywają bajtami strony kodowej (np. "ż" jako 1 bajt 0xBF —
;; sprawdzone: (vla-get-FullName ...) daje to samo). Plik panelu otwarty jest jako "utf8", ale AutoCAD 2015
;; w tym trybie nie przekodowuje takich bajtów — zapisuje się nieprawidłowy UTF-8. Panel później odsyła ten
;; sam (już uszkodzony) tekst z powrotem, więc porównanie z tup:dwgfull nigdy się nie zgadza -> "other",
;; przycisk "Edytor"/"+"/"Aktualizuj wszystko" z panelu nic nie robi, bez błędu (znaleziony 2026-11-17).
;; Obejście: identyfikator rysunku do porównania kodujemy jako same cyfry szesnastkowe (ASCII, odporne na
;; dowolne kodowanie pliku) — i panel, i LISP liczą go tą samą funkcją, więc nigdy nie trzeba dekodować.
(defun tup:hex4 (n / h)
  (setq h "0123456789ABCDEF")
  (strcat (substr h (1+ (fix (/ n 4096))) 1)
          (substr h (1+ (rem (fix (/ n 256)) 16)) 1)
          (substr h (1+ (rem (fix (/ n 16)) 16)) 1)
          (substr h (1+ (rem n 16)) 1)))

(defun tup:hexenc (s / r)
  (setq r "")
  (foreach c (vl-string->list s) (setq r (strcat r (tup:hex4 c))))
  r)

;; pole dla TableUp.exe zakodowane jako hex Z ZNACZNIKIEM "@h:" — exe (Hex.Decode) dekoduje tylko takie pola.
;; Bez znacznika arkusz o nazwie "2024" albo "BEEF" (pola z wtyczki, niekodowane) wyglądałby jak hex i zostałby zepsuty.
(defun tup:hexf (s) (strcat "@h:" (tup:hexenc (if s s ""))))

;; odwrotność tup:hex4 — 4 cyfry szesnastkowe -> liczba.
(defun tup:hex4dec (s / h v i p)
  (setq h "0123456789ABCDEF" v 0 i 1)
  (repeat 4
    (setq p (vl-string-search (substr s i 1) h)
          v (+ (* v 16) (if p p 0))
          i (1+ i)))
  v)

;; odkodowanie pola NAME/FILE/REL/SHEET z pliku wynikowego TableUp.exe (Hex.Encode — odwrotność tup:hexf,
;; tylko w drugą stronę: exe -> LISP). Bez znacznika "@h:" zwraca tekst bez zmian — tak wygląda pole, gdy exe
;; nie kodowało (Hex.Legacy=nil, czyli Unicode AutoLISP: LT, pełny AutoCAD 2021+ — tam zwykły (open ... "utf8")
;; już odczytuje poprawnie, patrz tup:oldlisp). (chr) na bajtowym AutoLISP przyjmuje kod jako bajt strony
;; kodowej rysunku wprost — dokładnie to, co trzeba (sprawdzone na AutoCAD 2015, odtwarzanie tabeli "Murek żelbetowy").
(defun tup:hexdec (s / r i)
  (if (and s (>= (strlen s) 3) (= (substr s 1 3) "@h:"))
    (progn
      (setq s (substr s 4) r "" i 1)
      (while (<= (+ i 3) (strlen s))
        (setq r (strcat r (chr (tup:hex4dec (substr s i 4)))) i (+ i 4)))
      r)
    (if s s "")))

;; jak tup:hexdec, ale dla TREŚCI KOMÓREK tabeli (MText), nie dla NAME/FILE/REL/SHEET. Różnica: znak spoza
;; strony kodowej rysunku (kod > FF, np. "∅" U+2205 — standardowy znak średnicy w zestawieniach zbrojenia,
;; patrz CLAUDE.md "Nowa znalezisko A") bajtowy (chr) nie przyjmie poprawnie (string jest jednobajtowy) —
;; znaleziono 2026-11-26: (chr 8709) nie daje błędu, ale znak po prostu znika z tekstu komórki (zweryfikowane
;; bezpośrednio w rysunku przez vla-GetText, nie tylko w logu). Zamiast (chr) wstawiamy dosłowny escape MText
;; "\U+XXXX" (zwykły tekst ASCII) — AutoCAD go rozumie w treści komórki tabeli tak samo jak %%d/%%p niezależnie
;; od strony kodowej, bo komórka i tak jest MText (patrz istniejące "{\fArial|b0|i0|c0;...}"). Dla NAME/FILE/
;; REL/SHEET to by nie zadziałało (to nie MText — "\U+2205" pokazałoby się dosłownie jako tekst), dlatego
;; zostaje tam zwykła tup:hexdec.
(defun tup:hexdec-cell (s / r i n)
  (if (and s (>= (strlen s) 3) (= (substr s 1 3) "@h:"))
    (progn
      (setq s (substr s 4) r "" i 1)
      (while (<= (+ i 3) (strlen s))
        (setq n (tup:hex4dec (substr s i 4)))
        (setq r (strcat r (if (> n 255) (strcat "\\U+" (substr s i 4)) (chr n))))
        (setq i (+ i 4)))
      r)
    (if s s "")))

;; ---------- naprawa literałów komunikatów na bajtowym AutoLISP (CLAUDE.md "Nowa znalezisko B", 2026-11-26) ----------
;; tableup.lsp jest zapisany w UTF-8. Bajtowy AutoLISP (AutoCAD 2015-2020) czyta go BEZ dekodowania UTF-8 —
;; każdy bajt z pliku ląduje w stringu jako osobny "znak" (polskie "ó" w pliku to 2 bajty UTF-8, 0xC3 0xB3,
;; oba lądują jako dwa osobne znaki o kodach 195 i 179 zamiast jednego "ó") — stąd mojibake w komunikatach
;; typu "zmienionych komórek". Dobra wiadomość: same bajty są nienaruszone, tylko źle pogrupowane w stringu —
;; da się je z powrotem złożyć w UTF-8 (prosty dekoder niżej) i zapisać jako bajt strony 1250 (albo \U+XXXX,
;; patrz tup:hexdec-cell, gdy znak spoza tabeli). Na nowym (Unicode) AutoLISP (LT, AutoCAD 2021+) plik czyta
;; się poprawnie od razu — tam tup:fixlit nic nie robi (patrz tup:oldlisp). Tabela ma tylko znaki, które
;; naprawdę występują w tekstach interfejsu (polskie litery z "ogonkiem" + typograficzne cudzysłowy/myślnik).
(defun tup:pl1250 (u)
  (cdr (assoc u '((260 . 165) (261 . 185) (262 . 198) (263 . 230) (280 . 202) (281 . 234)
                  (321 . 163) (322 . 179) (323 . 209) (324 . 241) (211 . 211) (243 . 243)
                  (346 . 140) (347 . 156) (377 . 143) (378 . 159) (379 . 175) (380 . 191)
                  (8222 . 132) (8221 . 148) (8212 . 151)))))

(defun tup:plchr (u / c)
  (setq c (tup:pl1250 u))
  (if c (chr c) (strcat "\\U+" (tup:hex4 u))))

;; s - literał ze źródła .lsp (dosłowny tekst, nie dane z Excela/LISP<->exe - te idą przez inne funkcje).
(defun tup:fixlit (s / codes n i b b2 b3 r)
  (if (not (tup:oldlisp))
    s
    (progn
      (setq codes (vl-string->list s) n (length codes) i 0 r "")
      (while (< i n)
        (setq b (nth i codes))
        (cond
          ((< b 128) (setq r (strcat r (chr b))) (setq i (1+ i)))
          ((and (>= b 192) (< b 224) (< (1+ i) n)
                (>= (setq b2 (nth (1+ i) codes)) 128) (< b2 192))
           (setq r (strcat r (tup:plchr (+ (* (- b 192) 64) (- b2 128)))))
           (setq i (+ i 2)))
          ((and (>= b 224) (< b 240) (< (+ i 2) n)
                (>= (setq b2 (nth (1+ i) codes)) 128) (< b2 192)
                (>= (setq b3 (nth (+ i 2) codes)) 128) (< b3 192))
           (setq r (strcat r (tup:plchr (+ (* (- b 224) 4096) (* (- b2 128) 64) (- b3 128)))))
           (setq i (+ i 3)))
          (T (setq r (strcat r (chr b))) (setq i (1+ i)))))
      r)))

;; Numer strony kodowej rysunku z $DWGCODEPAGE ("ANSI_1250" -> 1250). Odkryte 2026-11-18: litery spoza ASCII
;; (np. polskie "ż") AutoLISP w AutoCAD 2015 (ros. lokalizacja) trzyma poprawnie jako bajty TEJ strony kodowej —
;; nie systemowej (cp1251) — ale traci je przy KAŻDYM wyjściu na zewnątrz (plik, wiersz poleceń execa), bo tam
;; używana jest już strona systemowa. Obejście: kodować takie pola jako hex (tup:hexenc — czysty ASCII, nic go
;; nie psuje) i osobno podawać exe tę stronę kodową, żeby mógł odkodować bajty poprawnie (Encoding.GetEncoding).
(defun tup:codepage (/ s p n)
  (setq s (getvar "DWGCODEPAGE") n 0)
  (if (and s (setq p (vl-string-search "_" s))) (setq n (atoi (substr s (+ p 2)))))
  (if (> n 0) n 1252))

;; identyfikator bieżącego rysunku do porównania (patrz wyżej) — nie do pokazania użytkownikowi
(defun tup:dwgid () (tup:hexenc (tup:dwgfull)))

(defun tup:writeline (fn s / fh)
  (if (setq fh (tup:open fn "w")) (progn (write-line s fh) (close fh))))

;; lista tabel dla panelu; cells = T — także treść tabel bez odcisku (wolniej: czyta komórki)
;; 2. pole nagłówka ("rysunek") to identyfikator do porównania (tup:dwgid), nie ścieżka do pokazania —
;; panel sam niczego z niego nie czyta poza tym, żeby to samo odesłać z powrotem.
(defun tup:panelwrite (cells / th r)
  (setq th (getvar "COLORTHEME"))
  ;; treść WSZYSTKICH tabel (także z odciskiem): bez niej odcisk daje fałszywe "Excel zmieniony" (okno nie ma czego podświetlić)
  (setq *tup-allcells* cells)
  (setq r (vl-catch-all-apply 'tup:writelist2
            (list (tup:pf "list") T (if cells (tup:pf "cells"))
                  ;; ostatnie pole = to samo co --legacy dla okna (panel startuje bez argumentów, czyta to z nagłówka)
                  (tup:join (list "#DWG" (tup:dwgid) (tup:hexf (tup:dwgdir)) (if th (itoa th) "0") (itoa (tup:codepage))
                                   (if (tup:oldlisp) "1" "0")) "\t"))))
  (setq *tup-allcells* nil)
  (if (vl-catch-all-error-p r) (error (vl-catch-all-error-message r)) r))

;; panel żyje: plik pulsu zapisany w ciągu ostatnich kilku sekund
(defun tup:panelalive (/ st now)
  (and (tup:panelon)
       (setq st (vl-catch-all-apply 'vl-file-systime (list (tup:pf "on"))))
       (not (vl-catch-all-error-p st))
       st
       (progn
         (setq now (* 86400.0 (- (getvar "DATE") (fix (getvar "DATE")))))
         (< (abs (- now (+ (* 3600 (nth 4 st)) (* 60 (nth 5 st)) (nth 6 st)))) 5))))

;; Reaktory: stan "zajęty" dla panelu i lista od nowa po komendach / przy zmianie rysunku.
;; Bez reaktorów (gdyby CAD ich nie miał) panel działa dalej — listę odświeża ↻ i każda akcja z panelu.
(setq *tup-cmdn* 0 *tup-lisp* nil)

(defun tup:setbusy (/ b)
  (setq b (if (or (> *tup-cmdn* 0) *tup-lisp*) "1" "0"))
  (if (/= b *tup-busy*)
    (progn (setq *tup-busy* b) (vl-catch-all-apply 'tup:writeline (list (tup:pf "busy") b)))))

(defun tup:r-cmdstart (r a) (setq *tup-cmdn* (1+ *tup-cmdn*)) (tup:setbusy))

(defun tup:r-cmdend (r a / c)
  (setq *tup-cmdn* (max 0 (1- *tup-cmdn*)))
  (tup:setbusy)
  (setq c (strcase (if (car a) (car a) "")))
  ;; tylko komendy, które mogą zmienić tabele (dodać, usunąć, zmienić treść); LINE, MOVE itp. — bez listy od nowa
  (if (and (= *tup-cmdn* 0) (not *tup-lisp*) (tup:panelon) (not (wcmatch c "TABLEUP*"))
           (wcmatch c (strcat "*ERASE*,DELETE*,U,UNDO,REDO,MREDO,OOPS,*COPY*,*PASTE*,CUT*,*INSERT*,*TABLE*,*DATALINK*,"
                              "*EXPLODE*,*PURGE*,MATCHPROP,*BLOCK*,*ARRAY*,MIRROR,*CELL*,*ROW*,*COLUMN*,*MERGE*,PROPERTIES,"
                              "*XREF*,*ATTACH*,*BIND*,REFEDIT,REFCLOSE,AUDIT,RECOVER")))
    (vl-catch-all-apply 'tup:panelwrite (list nil))))

(defun tup:r-lstart (r a) (setq *tup-lisp* T) (tup:setbusy))
;; po LISP, który zapisał tabele (TU, TABLEUPALL, okno) — panel dostaje listę od nowa
(defun tup:r-lend (r a)
  (setq *tup-lisp* nil)
  (tup:setbusy)
  (if (and *tup-dirty* (tup:panelon))
    (progn (setq *tup-dirty* nil) (vl-catch-all-apply 'tup:panelwrite (list T)))))

;; zaznaczenie w rysunku -> panel podświetla te tabele ("Aktualizuj zaznaczone").
;; Plik sel: rysunek \t uchwyt \t uchwyt ...; zapis tylko gdy zestaw zaznaczonych tabel się zmienił (bez entget tabel — szybkie).
(defun tup:r-sel (r a / ss i l s)
  (if (tup:panelon)
    (progn
      (setq ss (ssget "_I" '((0 . "ACAD_TABLE"))) i 0)
      (if ss (repeat (min (sslength ss) 500) (setq l (cons (tup:handle (ssname ss i)) l) i (1+ i))))
      (setq s (tup:join (cons (tup:dwgid) (reverse l)) "\t"))
      (if (/= s *tup-sel*)
        (progn (setq *tup-sel* s) (vl-catch-all-apply 'tup:writeline (list (tup:pf "sel") s)))))))

;; rysunek stał się aktywny (reaktor tego rysunku działa tylko, gdy on jest aktywny)
(defun tup:r-doc (r a)
  (setq *tup-cmdn* 0 *tup-busy* nil *tup-sel* nil)
  (tup:setbusy)
  (if (tup:panelon) (vl-catch-all-apply 'tup:panelwrite (list T)))
  (vl-catch-all-apply 'tup:r-sel (list nil nil)))

(defun tup:r-close (r a)
  (if (tup:panelon) (vl-catch-all-apply 'tup:writeline (list (tup:pf "list") "#DWG\t\t\t0"))))

(defun tup:reactors (/ r)
  (if (and (not *tup-reactors*) (= (type vlr-command-reactor) 'SUBR))
    (progn
      (setq r (vl-catch-all-apply
                '(lambda ()
                   (list
                     (vlr-command-reactor "TABLEUP" '((:vlr-commandWillStart . tup:r-cmdstart) (:vlr-commandEnded . tup:r-cmdend)
                                                       (:vlr-commandCancelled . tup:r-cmdend) (:vlr-commandFailed . tup:r-cmdend)))
                     (vlr-lisp-reactor "TABLEUP" '((:vlr-lispWillStart . tup:r-lstart) (:vlr-lispEnded . tup:r-lend)
                                                    (:vlr-lispCancelled . tup:r-lend)))
                     (vlr-docmanager-reactor "TABLEUP" '((:vlr-documentBecameCurrent . tup:r-doc)))
                     (vlr-miscellaneous-reactor "TABLEUP" '((:vlr-pickfirstModified . tup:r-sel)))
                     (vlr-dwg-reactor "TABLEUP" '((:vlr-beginClose . tup:r-close)))))))
      (if (vl-catch-all-error-p r)
        (tup:log (strcat "reaktory: " (vl-catch-all-error-message r)))
        (setq *tup-reactors* r)))))

;; TABLEUPPANEL: panel z listą tabel (start TableUp.exe --panel albo pokazanie już otwartego)
(defun c:TABLEUPPANEL (/ hwnd)
  (tup:reactors)
  (tup:panelwrite T)
  (cond
    ((tup:panelalive) (tup:writeline (tup:pf "show") (rtos (getvar "CDATE") 2 8)))
    ((not (findfile *tup-exe*)) (alert (tup:tf 'noprogram (list *tup-exe*))))
    (T
     (setq hwnd (vl-catch-all-apply '(lambda () (vla-get-HWND (vlax-get-acad-object)))))
     (startapp *tup-exe* (strcat "--panel 1" (if (and hwnd (not (vl-catch-all-error-p hwnd))) (strcat " --owner " (itoa hwnd)) "")))
     (princ (tup:t 'panelopen))))
  (princ))

;; przerwana prośba panelu (błąd / Esc w LISP): panel przestaje czekać na "done"
(setq *tup-req* nil)
(defun tup:reqerror ()
  (if *tup-req*
    (progn (vl-catch-all-apply 'tup:writeline (list (tup:pf "done") (strcat *tup-req* "\terror"))) (setq *tup-req* nil))))

;; TABLEUPPANELDO: prośba z panelu (panel wpisuje tę komendę do linii poleceń)
(defun c:TABLEUPPANELDO (/ req fh l kind id arg dwg st en bid tables echo *error*)
  (defun *error* (msg)
    (if echo (setvar "CMDECHO" echo))
    (tup:reqerror)
    (if (and msg (not (wcmatch (strcase msg) "*BREAK*,*CANCEL*,*ANULUJ*,*PRZERW*"))) (princ (tup:tf 'err (list msg))))
    (princ))
  (setq req (tup:pf "req"))
  ;; UTF-8: ścieżki z polskimi literami
  (if (and (findfile req) (setq fh (tup:open req "r")))
    (progn (setq l (read-line fh)) (close fh) (vl-file-delete req)))
  (if l
    (progn
      (setq l (tup:split l "\t") kind (nth 0 l) id (nth 1 l) arg (nth 2 l) dwg (nth 3 l) st "done")
      (if (null arg) (setq arg ""))
      (tup:writeline (tup:pf "done") (strcat id "\tstart"))
      (setq *tup-req* id)
      (cond
        ;; lista była z innego rysunku — nic nie robimy
        ((and dwg (/= dwg "") (/= (strcase dwg) (strcase (tup:dwgid)))) (setq st "other"))
        ;; dane z Excela przygotowane przez panel -> tabele (bloki "h:uchwyt")
        ((= kind "apply")
         (if (findfile (tup:tmp "tableup_result.txt")) (vl-file-delete (tup:tmp "tableup_result.txt")))
         (foreach blk (tup:read arg)
           (setq bid (cadr (assoc "BEGIN" blk)))
           (if (and bid (wcmatch bid "h:*") (setq en (handent (substr bid 3))) (entget en)
                    (= (cdr (assoc 0 (entget en))) "ACAD_TABLE"))
             (setq tables (cons (cons bid en) tables))))
         (tup:applyall arg tables))
        ((= kind "zoom")
         (if (and (setq en (handent arg)) (entget en))
           (progn
             (setq echo (getvar "CMDECHO"))
             (setvar "CMDECHO" 0)
             (command "_.ZOOM" "_O" en "")
             (setvar "CMDECHO" echo)
             (sssetfirst nil (ssadd en)))))
        ;; klik w panelu -> te tabele zaznaczone w rysunku (uchwyty po przecinku; pusto = odznacz)
        ((= kind "select")
         (setq tables (ssadd))
         (foreach h (tup:split arg ",")
           (if (and (/= h "") (setq en (handent h)) (entget en)) (ssadd en tables)))
         (sssetfirst nil (if (> (sslength tables) 0) tables)))
        ;; czerwony krzyżyk / "Usuń łącza bez tabeli": uchwyty po przecinku, wszystkie w tym jednym poleceniu (jedno U cofa całość);
        ;; lista w panelu mogła się zestarzeć — łącze, które ma już tabelę, zostaje (odpowiedź hastable:N)
        ((= kind "delete")
         (setq bid 0)
         (foreach h (tup:split arg ",")
           (if (and (/= h "") (setq en (handent h)) (entget en) (= (cdr (assoc 0 (entget en))) "DATALINK"))
             (if (tup:dlhastable en)
               (setq bid (1+ bid))
               (tup:deldatalink en))))
         (if (> bid 0) (setq st (strcat "hastable:" (itoa bid)))))
        ((= kind "edit") (tup:listwin (if (/= arg "") arg) (/= arg "")))
        ;; "+" w panelu: duże okno od razu w trybie nowego połączenia (jak TABLEUPNEW)
        ((= kind "new") (setq *tup-start* "new") (tup:listwin nil nil)))
      (setq *tup-req* nil)
      ;; zaznaczenie nie zmienia tabel — bez czytania listy od nowa
      (if (/= kind "select") (vl-catch-all-apply 'tup:panelwrite (list T)))
      (setq *tup-dirty* nil)
      (tup:writeline (tup:pf "done") (strcat id "\t" st))))
  (princ))

;; zestaw wyboru -> lista ename
(defun tup:sslist (ss / i l)
  (setq i 0)
  (if ss (repeat (sslength ss) (setq l (cons (ssname ss i) l) i (1+ i))))
  (reverse l))

;; tabele zaznaczone przed komendą
(defun tup:seltables () (tup:sslist (ssget "_I" '((0 . "ACAD_TABLE")))))

;; TABLEUPEDIT: duże okno na zaznaczonej tabeli, bez zaznaczenia — z listą wszystkich tabel
(defun c:TABLEUPEDIT (/ l)
  (setq l (tup:seltables))
  (sssetfirst nil nil)
  (if l (tup:listwin (tup:handle (car l)) T) (tup:listwin nil nil))
  (princ))

;; TABLEUPLIST: duże okno z listą wszystkich tabel rysunku — zawsze, także gdy coś jest zaznaczone (przycisk "Edytor tabel")
(defun c:TABLEUPLIST ()
  (sssetfirst nil nil)
  (tup:listwin nil nil)
  (princ))

;; TABLEUPSEL: zaznaczone tabele od razu dostają dane z Excela (też jedna), bez okna; bez zaznaczenia — wskaż je
(defun c:TABLEUPSEL (/ l)
  (setq l (tup:seltables))
  (if (not l)
    (progn
      (princ (tup:t 'picktables))
      (setq l (tup:sslist (ssget '((0 . "ACAD_TABLE")))))))
  (sssetfirst nil nil)
  (if l (tup:batch l))
  (princ))

;; TABLEUPNEW: duże okno od razu z nowym połączeniem (wybór pliku Excel)
(defun c:TABLEUPNEW () (setq *tup-start* "new") (tup:listwin nil nil) (princ))

;; TABLEUPRELINK: duże okno od razu ze zmianą lokalizacji pliku
(defun c:TABLEUPRELINK () (setq *tup-start* "relocate") (tup:listwin nil nil) (princ))

;; TABLEUPOPEN: plik Excel zaznaczonej (albo wskazanej) tabeli, na jej arkuszu i zakresie.
;; Excela otwiera TableUp.exe (ExcelOpen.cs): w LT vlax-create-object / vlax-get-object zwracają nil, LISP do Excela nie sięgnie.
(defun c:TABLEUPOPEN (/ en e link)
  (setq en (car (tup:seltables)))
  (if (not en)
    (progn
      (setq e (vl-catch-all-apply 'entsel (list (tup:t 'picktable))))
      (if (and e (not (vl-catch-all-error-p e)) (= (cdr (assoc 0 (entget (car e)))) "ACAD_TABLE"))
        (setq en (car e)))))
  (cond
    ((not en) (princ (tup:t 'nopick)))
    ((not (setq link (tup:link en))) (princ (tup:t 'notlinked)))
    ((not (findfile *tup-exe*)) (alert (tup:tf 'noprogram (list *tup-exe*))))
    (T
     (startapp *tup-exe* (strcat "--excel 1 --file " (tup:q (nth 0 link)) " --rel " (tup:q (tup:hexf (nth 1 link)))
                                  " --sheet " (tup:q (tup:hexf (nth 2 link))) " --range " (tup:q (nth 3 link))
                                  " --dwgdir " (tup:q (tup:hexf (tup:dwgdir)))
                                  " --codepage " (itoa (tup:codepage))))
     (princ (tup:t 'openexcel))))
  (princ))

(defun c:TABLEUP (/ ss)
  ;; jedna zaznaczona tabela -> okno od razu na niej; kilka -> od razu aktualizacja tylko ich;
  ;; bez zaznaczenia -> panel (jak we wtyczce pełnego AutoCAD)
  (tup:log (strcat "--- TU " (menucmd "M=$(edtime,$(getvar,date),YYYY-MO-DD HH:MM:SS)") "  wersja: " (tup:version)))
  (setq ss (ssget "_I" '((0 . "ACAD_TABLE"))))
  (sssetfirst nil nil)
  (cond
    ((and ss (= (sslength ss) 1)) (tup:listwin (tup:handle (ssname ss 0)) T))
    (ss (tup:batch (tup:sslist ss)))
    (T (c:TABLEUPPANEL)))
  (princ))

;; krótka komenda: wybrana przy instalacji (%LOCALAPPDATA%\TABLEUP\command.txt), domyślnie TU
(setq *tup-cmd* (tup:readfirst (strcat (getenv "LOCALAPPDATA") "\\TABLEUP\\command.txt")))
(setq *tup-cmd* (if *tup-cmd* (strcase (vl-string-trim " \t\r\n" *tup-cmd*)) ""))
(if (or (= *tup-cmd* "") (wcmatch *tup-cmd* "*[~A-Z0-9_]*") (wcmatch *tup-cmd* "#*") (= *tup-cmd* "TABLEUP"))
  (setq *tup-cmd* "TU"))
(eval (read (strcat "(defun c:" *tup-cmd* " () (c:TABLEUP))")))

;; szybkie odświeżenie wszystkich tabel bez okna (wartości z Excela, format tabel zostaje)
(defun c:TABLEUPALL () (tup:batch nil) (princ))

;; odświeżenie bez okna; only — lista tabel (ename) do odświeżenia, nil = wszystkie
(defun tup:batch (only / listfn out tables)
  (setq listfn (tup:tmp "tableup_list.txt")
        out (tup:tmp "tableup_out.txt")
        *tup-only* only
        tables (vl-catch-all-apply 'tup:writelist (list listfn nil))
        *tup-only* nil)
  (if (vl-catch-all-error-p tables) (setq tables nil))
  (if (not tables)
    (princ (if only (tup:t 'selnotlinked) (tup:t 'nolinked)))
    (progn
      (princ (if only (tup:tf 'updatingsel (list (length tables))) (tup:tf 'updating (list (length tables)))))
      (if (tup:run (strcat "--batch " (tup:q listfn) " --out " (tup:q out) " --dwgdir " (tup:q (tup:hexf (tup:dwgdir)))
                            " --codepage " (itoa (tup:codepage)) (if (tup:oldlisp) " --legacy 1" "")) out)
        (tup:applyall out tables)
        (princ (tup:t 'exenoreply)))))
  (princ))

;; chwila dnia w sekundach (z ułamkiem) — do pomiaru czasu; ta sama sztuczka co tup:panelalive
(defun tup:now () (* 86400.0 (- (getvar "DATE") (fix (getvar "DATE")))))

;; TUPBENCH (tymczasowe, do porównania z pełnym AutoCAD): czas natywnego DATALINKUPDATE
;; na tych samych tabelach co TABLEUPALL. Wynik też w %TEMP%\tableup_bench.txt.
;; Zaznaczenie przekazane wprost do komendy (bez "WSZYSTKO" po całym rysunku) — inaczej na dużym
;; rysunku większość czasu idzie na przegląd encji, a nie na sam DATALINKUPDATE.
(defun c:TUPBENCH (/ d key ss tb n echo mutt t0 t1 tnat tupd outp *error*)
  (defun *error* (msg)
    (if mutt (setvar "NOMUTT" mutt))
    (if echo (setvar "CMDECHO" echo))
    (if (and msg (not (wcmatch (strcase msg) "*BREAK*,*CANCEL*,*ANULUJ*,*PRZERW*"))) (princ (strcat (tup:fixlit "\nBłąd: ") msg)))
    (princ))
  (vl-load-com)
  (setq ss (ssadd) n 0)
  (foreach p (dictsearch (namedobjdict) "ACAD_DATALINK")
    (if (tup:dlentry p)
      (progn
        (setq n (1+ n))
        (if (setq tb (tup:dltable (cdr p))) (ssadd tb ss)))))
  (princ (strcat "\nTUPBENCH: " (itoa n) (tup:fixlit " łączy DATALINK, ") (itoa (sslength ss)) (tup:fixlit " z tabelą w rysunku.\n")))
  (if (= (sslength ss) 0)
    (princ "\nTUPBENCH: brak tabel do testu.")
    (progn
      (setq echo (getvar "CMDECHO") mutt (getvar "NOMUTT"))
      (setvar "CMDECHO" 0) (setvar "NOMUTT" 1)
      (setq t0 (tup:now))
      (vl-catch-all-apply 'command-s (list "_.DATALINKUPDATE" "" ss ""))
      (setq t1 (tup:now))
      (setvar "NOMUTT" mutt) (setvar "CMDECHO" echo)
      (setq tnat (- t1 t0))
      (princ (strcat "\nTUPBENCH natywny DATALINKUPDATE: " (rtos tnat 2 2) " s"))
      (setq t0 (tup:now))
      (c:TABLEUPALL)
      (setq t1 (tup:now))
      (setq tupd (- t1 t0))
      (princ (strcat "\nTUPBENCH TABLEUPALL: " (rtos tupd 2 2) " s"))
      (setq outp (open (tup:tmp "tableup_bench.txt") "w"))
      (write-line (strcat "links=" (itoa n)) outp)
      (write-line (strcat "tables=" (itoa (sslength ss))) outp)
      (write-line (strcat "native_s=" (rtos tnat 2 2)) outp)
      (write-line (strcat "tableup_s=" (rtos tupd 2 2)) outp)
      (close outp)))
  (princ))

;; Karta wstążki i pasek narzędzi LT (częściowy CUIx). LT sam pamięta wczytany plik, więc ładowanie tylko raz.
;; vla-Load zamiast CUILOAD: bez FILEDIA i bez command podczas wczytywania LISP. Pełny AutoCAD ma swoją wstążkę we wtyczce.
;; Przy włączonej wstążce pasek narzędzi od razu schowany — jest dla widoku klasycznego.
(defun tup:islt () (and (wcmatch (getvar "PRODUCT") "AutoCAD LT*") (vlax-get-acad-object)))   ; konsola — bez vla, bez wstążki

;; T = stary, bajtowy AutoLISP (pełny AutoCAD 2015-2020, R20-R23) — jedyny przypadek w praktyce: każda
;; obsługiwana LT (2024+) i pełny AutoCAD 2021+ (gdzie LISP+exe w ogóle jest używane, choć zwykle wtyczka)
;; ma już Unicode AutoLISP. Używane do --legacy dla TableUp.exe (patrz Hex.Encode) — koduje pola NAME/FILE/
;; REL/SHEET w pliku wynikowym jako hex, bo zwykły (open ... "utf8") tu ich poprawnie nie odczyta z powrotem.
(defun tup:oldlisp () (and (not (tup:islt)) (< (atoi (getvar "ACADVER")) 24)))
(defun tup:cuifile () (findfile (strcat (getenv "LOCALAPPDATA") "\\TABLEUP\\TABLEUP_LT.cuix")))

(defun tup:loadcui (/ f r)
  (if (and (tup:islt) (not (menugroup "TABLEUP_LT")) (setq f (tup:cuifile)))
    (progn
      (setq r (vl-catch-all-apply
                '(lambda (/ g)
                   (setq g (vla-Load (vla-get-MenuGroups (vlax-get-acad-object)) f))
                   (if (= (getvar "RIBBONSTATE") 1)
                     (vla-put-Visible (vla-Item (vla-get-Toolbars g) "TABLEUP") :vlax-false)))))
      (tup:log (strcat "wstążka LT: " (if (vl-catch-all-error-p r) (vl-catch-all-error-message r) "wczytano " ) f)))))

;; Karta z częściowego CUIx nie zawsze jest na wstążce: plik wczytany przy wyłączonej wstążce (widok klasyczny) zostawia
;; pasek narzędzi, ale karty w obszarze roboczym nie ma — nie ma jej nawet w menu "Pokaż karty" (u kolegi i u użytkownika
;; na LT 2027, 2026-11-18). Pomaga wczytanie pliku jeszcze raz przy włączonej wstążce (sprawdzone: TABLEUPRIBBON).
;; Robimy to samo raz na obszar roboczy: znacznik ribbon_lt_<nazwa obszaru w hex>.txt w folderze instalacji.
;; Pasek narzędzi zostaje widoczny albo schowany tak jak przed ponownym wczytaniem (część osób pracuje w widoku klasycznym).
(defun tup:tabflag () (strcat (getenv "LOCALAPPDATA") "\\TABLEUP\\ribbon_lt_" (tup:hexenc (strcase (getvar "WSCURRENT"))) ".txt"))

(defun tup:reloadcui (f)
  (vl-catch-all-apply
    '(lambda (/ mgs g vis)
       (setq mgs (vla-get-MenuGroups (vlax-get-acad-object)))
       (if (menugroup "TABLEUP_LT")
         (progn
           (setq vis (vl-catch-all-apply '(lambda () (vla-get-Visible (vla-Item (vla-get-Toolbars (vla-Item mgs "TABLEUP_LT")) "TABLEUP")))))
           (vla-Unload (vla-Item mgs "TABLEUP_LT"))))
       (setq g (vla-Load mgs f))
       (if (and vis (not (vl-catch-all-error-p vis)))
         (vla-put-Visible (vla-Item (vla-get-Toolbars g) "TABLEUP") vis)))))

(defun tup:ensuretab (/ f fl r)
  (if (and (tup:islt) (= (getvar "RIBBONSTATE") 1) (menugroup "TABLEUP_LT") (setq f (tup:cuifile))
           (not (findfile (setq fl (tup:tabflag)))))
    (progn
      (setq r (tup:reloadcui f))
      (if (not (vl-catch-all-error-p r)) (tup:writeline fl "1"))
      (tup:log (strcat "wstążka LT, karta w obszarze roboczym „" (getvar "WSCURRENT") "”: "
                        (if (vl-catch-all-error-p r) (vl-catch-all-error-message r) "wczytano ponownie"))))))

;; Poprzedni program (UPDTABLE): instalator go usuwa, ale LT dalej pamięta jego menu (karta i pasek). Odłączamy je raz;
;; plik menu instalator zostawił właśnie po to (LT zgłaszałby brak pliku) — po odłączeniu kasujemy.
(defun tup:oldcui (/ r f)
  (setq f (strcat (getenv "LOCALAPPDATA") "\\UPDTABLE\\UPDTABLE_LT.cuix"))
  (if (and (tup:islt) (not (findfile (strcat (getenv "LOCALAPPDATA") "\\UPDTABLE\\UpdTable.exe"))))
    (progn
      (if (menugroup "UPDTABLE_LT")
        (progn
          (setq r (vl-catch-all-apply
                    '(lambda () (vla-Unload (vla-Item (vla-get-MenuGroups (vlax-get-acad-object)) "UPDTABLE_LT")))))
          (tup:log (strcat "menu UPDTABLE w LT: " (if (vl-catch-all-error-p r) (vl-catch-all-error-message r) "odłączono")))))
      (if (and (not (menugroup "UPDTABLE_LT")) (findfile f)) (vl-file-delete f)))))

(vl-catch-all-apply 'tup:oldcui)
(tup:loadcui)
(vl-catch-all-apply 'tup:ensuretab)

;; TABLEUPRIBBON (LT): karta TABLEUP wczytana od nowa w bieżącym obszarze roboczym — gdy mimo wszystko jej nie widać.
(defun c:TABLEUPRIBBON (/ f r)
  (setq f (tup:cuifile))
  (cond
    ((not (wcmatch (getvar "PRODUCT") "AutoCAD LT*"))
     (princ (tup:t 'ribbonltonly)))
    ((not f) (princ (tup:t 'nocuix)))
    (T
     (setq r (tup:reloadcui f))
     (if (and (not (vl-catch-all-error-p r)) (= (getvar "RIBBONSTATE") 1)) (tup:writeline (tup:tabflag) "1"))
     (tup:log (strcat "wstążka LT (TABLEUPRIBBON): " (if (vl-catch-all-error-p r) (vl-catch-all-error-message r) "wczytano ponownie ") f))
     (princ (if (vl-catch-all-error-p r)
              (tup:tf 'tabfailed (list (vl-catch-all-error-message r)))
              (tup:t 'tabloaded)))))
  (princ))

;; reaktory dla panelu; nowy rysunek przy otwartym panelu -> panel od razu pokazuje jego tabele
(tup:reactors)
(if (tup:panelon) (vl-catch-all-apply 'tup:panelwrite (list T)))

;; 1.5: ustawienie z %LOCALAPPDATA%\TABLEUP\settings.txt ("klucz=wartość", zapisuje okno ustawień ⚙); nil = brak
(defun tup:setting (key / fh l r)
  (if (setq fh (open (strcat (getenv "LOCALAPPDATA") "\\TABLEUP\\settings.txt") "r"))
    (progn
      (while (setq l (read-line fh))
        (if (wcmatch (strcase l) (strcat (strcase key) "=*")) (setq r (substr l (+ (strlen key) 2)))))
      (close fh)))
  r)

;; 1.5: powiadomienie po otwarciu rysunku — lista tabel (z treścią tabel bez odcisku) i TableUp.exe --notify BEZ czekania:
;; Excel czyta osobny proces, CAD od razu pracuje dalej; okienko obok CAD tylko gdy są zmiany w Excelu / problem z plikiem.
;; Nie przy otwartym panelu (panel i tak pokazuje stan), nie w nowym rysunku bez nazwy, wyłączane w ustawieniach.
;; nowa wersja na serwerze: włączone w ustawieniach i dziś jeszcze nie sprawdzano (exe zapisuje "updatechecked")
(defun tup:updatedue ()
  (and (/= (tup:setting "updatecheck") "0")
       (findfile (strcat (getenv "LOCALAPPDATA") "\\TABLEUP\\source.txt"))
       (/= (tup:setting "updatechecked") (menucmd "M=$(edtime,$(getvar,date),YYYY-MO-DD)"))))

(defun tup:notify (/ id fn cf tables hw t0 tabs upd)
  (setq tabs (and (/= (tup:setting "notify") "0")
                  (= (getvar "DWGTITLED") 1)
                  (not (tup:panelon))
                  (ssget "_X" '((0 . "ACAD_TABLE"))))
        upd (tup:updatedue))
  (if (and (or tabs upd) (findfile *tup-exe*))
    (progn
      (setq t0 (getvar "MILLISECS") id (itoa t0)
            fn (tup:tmp (strcat "tableup_notify_" id ".txt"))
            cf (tup:tmp (strcat "tableup_notify_" id "_cells.txt")))
      (if tabs
        (progn
          (setq *tup-allcells* T)   ; treść także tabel z odciskiem — bez niej fałszywe "Excel zmieniony"
          (setq tables (vl-catch-all-apply 'tup:writelist2 (list fn nil cf nil)))
          (setq *tup-allcells* nil)
          (if (vl-catch-all-error-p tables) (setq tables nil))
          (tup:log (strcat "powiadomienie: lista " (itoa (length tables)) " tabel, " (itoa (- (getvar "MILLISECS") t0)) " ms"))
          (if (not tables) (progn (vl-file-delete fn) (vl-file-delete cf)))))
      (if (or tables upd)
        (progn
          (setq hw (vl-catch-all-apply '(lambda () (vla-get-HWND (vlax-get-acad-object)))))
          (startapp *tup-exe*
                    (strcat "--notify " (tup:q (if tables fn "")) " --cells " (tup:q (if tables cf ""))
                            " --dwgdir " (tup:q (tup:hexf (tup:dwgdir)))
                            " --dwgname " (tup:q (tup:hexf (getvar "DWGNAME")))
                            " --cadtheme " (itoa (getvar "COLORTHEME"))
                            " --codepage " (itoa (tup:codepage)) (if (tup:oldlisp) " --legacy 1" "")
                            (if (and hw (not (vl-catch-all-error-p hw))) (strcat " --owner " (itoa hw)) ""))))))))
(vl-catch-all-apply 'tup:notify)

;; wersja z instalacji (version.txt) i program CAD — w dzienniku od razu widać, co i gdzie działa (diagnostyka u kolegów)
(defun tup:version (/ v) (if (setq v (tup:readfirst (strcat (getenv "LOCALAPPDATA") "\\TABLEUP\\version.txt"))) v "?"))
(tup:log (strcat "--- wczytano lsp " (menucmd "M=$(edtime,$(getvar,date),YYYY-MO-DD HH:MM:SS)") "  wersja: " (tup:version)
                  "  " (getvar "PRODUCT") " " (getvar "ACADVER") "  komenda: " *tup-cmd* "  exe: " *tup-exe*))
(princ (tup:tf 'loaded (list *tup-cmd*)))
(princ)
