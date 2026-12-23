// expect: a:t2,t3 t1:t2,t3 t2,t3
// The same part taken out by a second match instead of a field read
// (`let x = Rec(name = s, jobs = js) in match x with | Rec { jobs = tail } -> st with jobs = tail`):
// the binder is a part of the matched list, which the outer arm releases at its end, and a record
// update storing it, or the arm returning it, carried it out without a reference (a crash). A
// binder taken out of an arena binding borrows the owners that binding borrows.
type Rec =
    | name: Str
    | jobs: List(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1), tx(i + 2)]

let show (v: Rec) = v.name + ":" + Ashes.Text.join(",")(v.jobs)

let tail i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Rec(name = s, jobs = js)
            in
                match x with
                    | Rec { name = _n, jobs = rest } -> st with jobs = rest
        | [] -> st

let both i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Rec(name = s, jobs = js)
            in
                match x with
                    | Rec { name = n, jobs = rest } -> st with jobs = rest, name = n
        | [] -> st

let returned i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Rec(name = s, jobs = js)
            in
                match x with
                    | Rec { name = _n, jobs = rest } -> rest
        | [] -> st.jobs

let start = Rec(name = "a", jobs = ["b"])

Ashes.IO.print(show(tail(1)(start)) + " " + show(both(1)(start)) + " " + Ashes.Text.join(",")(returned(1)(start)))
