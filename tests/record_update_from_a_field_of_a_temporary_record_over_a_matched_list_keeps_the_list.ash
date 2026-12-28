// expect: a:t2,t3 t1:b t1:t2,t3 t8:t2,t3 a:t2,t3 a:t2,t3;t1:b; a:t2,t3t1 t1:t2,t3g
// A record update whose new field value is read out of a temporary record built over the parts
// of a matched fresh list (`let x = Rec(name = s, jobs = js) in st with jobs = x.jobs`). The
// field is a part of the list the arm releases at its end, and the updated record carried it out
// without a reference: the result was copied from freed cells (a crash, a count one too low for
// the head, an allocation failure for the nested record). A heap field read out of an arena
// binding retains the owners that binding borrows, as a read of the whole binding does.
type Rec =
    | name: Str
    | jobs: List(Str)

type Outer =
    | inner: Rec
    | tag: Str

let tx i = "t" + Ashes.Text.fromInt(i)

let ls i = [tx(i), tx(i + 1), tx(i + 2)]

let show (v: Rec) = v.name + ":" + Ashes.Text.join(",")(v.jobs)

let tail i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Rec(name = s, jobs = js)
            in st with jobs = x.jobs
        | [] -> st

let head i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Rec(name = s, jobs = js)
            in st with name = x.name
        | [] -> st

let both i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Rec(name = s, jobs = js)
            in st with name = x.name, jobs = x.jobs
        | [] -> st

let ofLet i =
    (let st = Rec(name = tx(i + 7), jobs = [tx(i + 8)])
    in
        match ls(i) with
            | s :: js ->
                let x = Rec(name = s, jobs = js)
                in st with jobs = x.jobs
            | [] -> st)

let partOfPart i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Outer(inner = Rec(name = s, jobs = js), tag = s)
            in
                let y = x.inner
                in st with jobs = y.jobs
        | [] -> st

let inList i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Rec(name = s, jobs = js)
            in [(st with jobs = x.jobs), (st with name = x.name)]
        | [] -> [st]

let stored i (st: Rec) =
    match ls(i) with
        | s :: js ->
            let x = Rec(name = s, jobs = js)
            in Outer(inner = (st with jobs = x.jobs), tag = x.name)
        | [] -> Outer(inner = st, tag = "none")

let innerRecord i (st: Outer) =
    match ls(i) with
        | s :: js ->
            let x = Outer(inner = Rec(name = s, jobs = js), tag = s)
            in st with inner = x.inner
        | [] -> st

let recursive all xs acc =
    match xs with
        | [] -> acc
        | v :: rest -> all(rest)(acc + show(v) + ";")

let start = Rec(name = "a", jobs = ["b"])

let kept = stored(1)(start)

let nested = innerRecord(1)(Outer(inner = start, tag = "g"))

Ashes.IO.print(show(tail(1)(start)) + " " + show(head(1)(start)) + " " + show(both(1)(start)) + " " + show(ofLet(1)) + " " + show(partOfPart(1)(start)) + " " + all(inList(1)(start))("") + " " + show(kept.inner) + kept.tag + " " + show(nested.inner) + nested.tag)
