// expect: t0|t1t1|t2t2|t3t3|t4t900|t5t5t5|t7|t6t6t106t8|192|t1t1t101t900|at4|1168
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let same (f: Unit -> Str) = f

type Named =
    | run: Unit -> Str
    | name: Str

let pr i = (mk(i), tx(i))

let mks i = [mk(i), mk(i + 100)]

let rc i = Named(run = mk(i), name = tx(i))

let recursive all (xs: List(Unit -> Str)) =
    match xs with
        | [] -> ""
        | x :: r -> x(Unit) + all(r)

let run t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r(Unit)
        | Error(_) -> "e"

let runs t =
    match Ashes.Task.run(t) with
        | Ok(r) -> r
        | Error(_) -> "e"

let runp t =
    match Ashes.Task.run(t) with
        | Ok((f, s)) -> f(Unit) + s
        | Error(_) -> "e"

let runl t =
    match Ashes.Task.run(t) with
        | Ok(xs) -> all(xs)
        | Error(_) -> "e"

let first i =
    async(let _w = await Ashes.Task.sleep(0)
    in
        match pr(i) with
            | (f, _) -> f)

let over i =
    async(let _w = await Ashes.Task.sleep(0)
    in
        match pr(i) with
            | (f, s) ->
                given (u: Unit) -> f(u) + s)

let whole i =
    async(let _w = await Ashes.Task.sleep(0)
    in pr(i))

let field i =
    async(let _w = await Ashes.Task.sleep(0)
    in
        let r = rc(i)
        in (r.run, r.name))

let beside i (st: Unit -> Str) =
    async(let _w = await Ashes.Task.sleep(0)
    in
        let f = mk(i)
        in [f, st])

let applied i =
    async(let _w = await Ashes.Task.sleep(0)
    in
        match pr(i) with
            | (f, s) -> mk(i)(Unit) + f(Unit) + s)

let onto i (st: Unit -> Str) =
    async(let _w = await Ashes.Task.sleep(0)
    in
        let q = mk(i)
        in
            q :: Ashes.Collection.List.append(mks(i))([st]))

let mixed i =
    async(let _w = await Ashes.Task.sleep(0)
    in
        if i == 4
        then (mk(i), "a")
        else pr(i))

let answered i =
    async(let _w = await Ashes.Task.sleep(0)
    in
        let q = mk(i)
        in
            let r = same(q)
            in r)

let pick i (f: Unit -> Str) =
    async(match await Ashes.Task.sleep(0) with
        | Ok(_) ->
            let q = cl("k" + Ashes.Text.fromInt(i))
            in
                let r = same(q)
                in
                    if i % 3 == 0
                    then f
                    else
                        if i % 3 == 1
                        then r
                        else
                            given (u: Unit) -> r(u) + f(u) + q(u)
        | Error(_) -> f)

let recursive go i (st: Unit -> Str) acc =
    if i == 0
    then
        acc + Ashes.Text.byteLength(st(Unit))
    else
        match st
        |> pick(i)
        |> Ashes.Task.run with
            | Ok(k) ->
                go(i - 1)(if i % 2 == 0
                then k
                else mk(i))(acc + Ashes.Text.byteLength(k(Unit)) + Ashes.Text.byteLength(st(Unit)))
            | Error(_) -> -1

let recursive many i acc =
    if i == 0
    then acc
    else
        many(i - 1)(acc + Ashes.Text.byteLength(i
        |> first
        |> run) + Ashes.Text.byteLength(i
        |> applied
        |> runs))

let swapped (p: (Unit -> Str, Str)) =
    match p with
        | (f, s) -> s + f(Unit)

let rounds =
    go(24)(mk(99))(0)

Ashes.IO.print(run(first(0)) + "|" + run(over(1)) + "|" + runp(whole(2)) + "|" + runp(field(3)) + "|" + runl(900
|> mk
|> beside(4)) + "|" + runs(applied(5)) + "|" + run(answered(7)) + "|" + runl(8
|> mk
|> onto(6)) + "|" + Ashes.Text.fromInt(rounds) + "|" + runl(900
|> mk
|> onto(1)) + "|" + swapped(match 4
|> mixed
|> Ashes.Task.run with
    | Ok(p) -> p
    | Error(_) -> pr(0)) + "|" + Ashes.Text.fromInt(many(100)(0)))
