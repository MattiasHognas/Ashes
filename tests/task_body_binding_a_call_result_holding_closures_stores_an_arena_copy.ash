// expect: t0 t900|t0 t4|t0|t1 t1 t2 t900|t0a t900b|t0 none|t0x|t0a t3t3|t11|t0t900 t3t900|t900t0 z|t03 t31|t6
type R =
    | f: Unit -> Str
    | s: Str

type S =
    | Fn(Str, Unit -> Str)
    | Plain(Str)

let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let mks i =
    if i % 4 == 3
    then []
    else [mk(i), mk(i + 100)]

let pr i = (mk(i), tx(i))

let ints i = [(mk(i), [i, i + 1, i + 2])]

let rr i = R(f = mk(i), s = tx(i))

let ms i =
    if i % 4 == 3
    then []
    else
        [i
        |> mk
        |> Fn(tx(i)), Plain("p")]

let recursive len xs =
    match xs with
        | [] -> 0
        | _ :: r -> 1 + len(r)

let run t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r(Unit)
        | Error(_) -> "e"

let runp t =
    match Ashes.Task.run(t) with
        | Ok((f, s)) -> f(Unit) + s
        | Error(_) -> "e"

let runl t =
    match Ashes.Task.run(t) with
        | Ok(f :: _) -> f(Unit)
        | Ok([]) -> "none"
        | Error(_) -> "e"

let runs t =
    match Ashes.Task.run(t) with
        | Ok(Fn(s, f)) -> f(Unit) + s
        | Ok(Plain(s)) -> s
        | Error(_) -> "e"

let headOf i (st: Unit -> Str) =
    async(let q = mks(i)
    in
        match q with
            | x :: _ -> x
            | [] -> st)

let oneOf i =
    async(let q = mk(i)
    in
        let r = mk(i + 1)
        in
            if i == 0
            then q
            else r)

let field i =
    async(let q = rr(i)
    in q.f)

let nested i (st: Unit -> Str) =
    async(match mks(i) with
        | x :: _ ->
            let q = mks(i + 1)
            in
                match q with
                    | y :: _ ->
                        if i == 0
                        then y
                        else x
                    | [] -> x
        | [] -> st)

let paired i (st: Unit -> Str) =
    async(let q = mks(i)
    in
        match q with
            | x :: _ -> (x, "a")
            | [] -> (st, "b"))

let whole i =
    async(let q = mks(i)
    in q)

let either i =
    async(if i == 0
    then (mk(i), "a")
    else pr(i))

let listed i =
    i
    |> ints
    |> async

let both i (st: Unit -> Str) =
    async(let f = mk(i)
    in (f, st(Unit)))

let state i (st: S) =
    async(match ms(i) with
        | x :: _ ->
            match x with
                | Fn(s, _) ->
                    match st with
                        | Fn(_, f) -> Fn(s)(f)
                        | _ -> Plain(s)
                | o -> o
        | [] -> st)

let over i =
    async(let q = mk(i)
    in
        given (u: Unit) -> q(Unit) + "x")

let consed i =
    async(let q = mk(i)
    in q :: mks(i))

let recursive loop i n (acc: Unit -> Str) =
    if i == n
    then acc(Unit)
    else
        match (let q = mks(i)
        in
            match q with
                | x :: _ -> x
                | [] -> acc)
        |> async
        |> Ashes.Task.run with
            | Ok(a) -> loop(i + 1)(n)(a)
            | Error(_) -> "e"

let count t =
    match Ashes.Task.run(t) with
        | Ok(f :: r) -> f(Unit) + Ashes.Text.fromInt(1 + len(r))
        | Ok([]) -> "none"
        | Error(_) -> "e"

let first t =
    match Ashes.Task.run(t) with
        | Ok((f, x :: _) :: _) -> f(Unit) + Ashes.Text.fromInt(x)
        | _ -> "no"

let st = mk(900)

Ashes.IO.print(run(headOf(0)(st)) + " " + run(headOf(3)(st)) + "|" + run(oneOf(0)) + " " + run(oneOf(3)) + "|" + run(field(0)) + "|" + run(nested(0)(st)) + " " + run(nested(1)(st)) + " " + run(nested(2)(st)) + " " + run(nested(3)(st)) + "|" + runp(paired(0)(st)) + " " + runp(paired(3)(st)) + "|" + runl(whole(0)) + " " + runl(whole(3)) + "|" + run(over(0)) + "|" + runp(either(0)) + " " + runp(either(3)) + "|" + first(listed(1)) + "|" + runp(both(0)(st)) + " " + runp(both(3)(st)) + "|" + runs(900
|> mk
|> Fn("q")
|> state(0)) + " " + runs(state(3)(Plain("z"))) + "|" + count(consed(0)) + " " + count(consed(3)) + "|" + loop(0)(8)(st))
