// expect: t0t0t0t0t0wt00t0t8t0|t1t1t51t1t1wt11t1t8t1#t0t0t0t0|t1t1t1t1#t0t0t0t0t0t9t0t0|t1t1t1t1t1t9t1t1#t0t0t0t0t0t3t0t0t0t3|t1t1t1t1t1t4t1t1t1t4#t77t70t70t77t70|t1t70t70t77t70
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let mks i = [mk(i), mk(i + 100)]

type R =
    | f: Unit -> Str
    | s: Str

let run t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r(Unit)
        | Error(_) -> "e"

let hd xs =
    match xs with
        | x :: _ -> x(Unit)
        | [] -> "n"

let runl t =
    match Ashes.Task.run(t) with
        | Ok(xs) -> hd(xs)
        | Error(_) -> "e"

let runs t =
    match Ashes.Task.run(t) with
        | Ok(s) -> s
        | Error(_) -> "e"

let idf (f: Unit -> Str) = f

let same x = x

let pick (f: Unit -> Str) i =
    if i == 0
    then f
    else mk(i + 50)

let left (p: (Unit -> Str, Str)) =
    match p with
        | (a, _) -> a

let first (xs: List(Unit -> Str)) (d: Unit -> Str) =
    match xs with
        | x :: _ -> x
        | [] -> d

let get (r: R) = r.f

let whole (r: R) = r

let made (f: Unit -> Str) i = R(f = f, s = tx(i))

let app (g: (Unit -> Str) -> Unit -> Str) (st: Unit -> Str) =
    st
    |> g
    |> async

let wrap (f: Unit -> Str) = cl(f(Unit) + "w")

let two (a: Unit -> Str) (b: Int) (u: Unit) = a(Unit) + Ashes.Text.fromInt(b)

let idl (xs: List(Unit -> Str)) = xs

let recursive walk i (f: Unit -> Str) =
    if i == 0
    then f
    else walk(i - 1)(f)

let held = mk(77)

let heldList = mks(70)

let global i =
    if i == 0
    then held
    else mk(i)

let globalList i = heldList

let runr t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r.f(Unit) + r.s
        | Error(_) -> "e"

let closures i =
    (let st = mk(i)
    in
        run(st
        |> idf
        |> async) + run(st
        |> same
        |> async) + run(i
        |> pick(st)
        |> async) + run(app(idf)(st)) + run(app(wrap)(st)) + run(i
        |> two(st)
        |> async) + run(st
        |> walk(3)
        |> async) + run(8
        |> mk
        |> walk(0)
        |> async) + st(Unit))

let lets i =
    (let st = mk(i)
    in
        run(async(let q = idf(st)
        in q)) + run(async(let q = idf(st)
        in
            if i == 0
            then q
            else idf(q))) + run(async(match (idf(st), 1) with
            | (f, _) -> f)) + st(Unit))

let parts i =
    (let p = (mk(i), tx(i))
    in
        let xs = mks(i)
        in
            let d = mk(9)
            in
                let r = R(f = mk(i), s = tx(i))
                in
                    run(p
                    |> left
                    |> async) + run(d
                    |> first(xs)
                    |> async) + run(r
                    |> get
                    |> async) + left(p)(Unit) + hd(xs) + d(Unit) + r.f(Unit) + r.s)

let values i =
    (let xs = mks(i)
    in
        let r = R(f = mk(i), s = tx(i))
        in
            let g = mk(i + 3)
            in
                runl(xs
                |> idl
                |> async) + runl(xs
                |> same
                |> async) + run(async(match idl(xs) with
                    | x :: _ -> x
                    | [] -> g)) + runr(r
                |> whole
                |> async) + runr(i
                |> made(g)
                |> async) + hd(xs) + r.f(Unit) + g(Unit))

let globals i =
    run(i
    |> global
    |> async) + runl(i
    |> globalList
    |> async) + run(async(let q = globalList(i)
    in
        match q with
            | x :: _ -> x
            | [] -> held)) + held(Unit) + hd(heldList)

let all f = f(0) + "|" + f(1)

Ashes.IO.print(all(closures) + "#" + all(lets) + "#" + all(parts) + "#" + all(values) + "#" + all(globals))
