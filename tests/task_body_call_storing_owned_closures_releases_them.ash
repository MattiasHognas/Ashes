// expect: t0.t5.t10540t0.t5.t105|t5.t10540t5.t105|t0|40|t0.t7.t5.t10540t0.t7.t5.t105|t0.t5.t10540t0.t5.t105|t0.t5.t105|t0t0|t0|t5.t105#t1.t6.t10640t1.t6.t106|t6.t10640t6.t106|t1|t1.t6.t10640t1.t6.t106|t1.t8.t6.t10640t1.t8.t6.t106|t1.t6.t10640t1.t6.t106|t1.t6.t106|t1t1|t1|t6.t106#9383
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let mks i = [mk(i), mk(i + 100)]

let pairOf (f: Unit -> Str) (s: Str) = (f, s)

let consOn (f: Unit -> Str) (xs: List(Unit -> Str)) = f :: xs

let maybe i (f: Unit -> Str) (xs: List(Unit -> Str)) =
    if i % 2 == 0
    then []
    else f :: xs

let all xs =
    xs
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(".")

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let runAll t =
    match Ashes.Task.run(t) with
        | Ok(xs) ->
            all(xs) + Ashes.Text.fromInt([]
            |> noise(40)
            |> Ashes.Collection.List.length) + all(xs)
        | Error(_) -> "e"

let runOne t =
    match Ashes.Task.run(t) with
        | Ok(f) -> f(Unit)
        | Error(_) -> "e"

let runPair t =
    match Ashes.Task.run(t) with
        | Ok((f, s)) -> f(Unit) + s
        | Error(_) -> "e"

let go i =
    (let st = mk(i)
    in
        let xs = mks(i + 5)
        in
            Ashes.Text.join("|")([xs
            |> consOn(st)
            |> async
            |> runAll, (match consOn(st)(xs) with
                | _ :: r -> r
                | [] -> [])
            |> async
            |> runAll, (match consOn(st)(xs) with
                | f :: _ -> f
                | [] -> st)
            |> async
            |> runOne, xs
            |> maybe(i)(st)
            |> async
            |> runAll, xs
            |> consOn(mk(i + 7))
            |> consOn(st)
            |> async
            |> runAll, (let a = consOn(st)(xs)
            in
                let b = consOn(st)(a)
                in a)
            |> async
            |> runAll, (let a = consOn(st)(xs)
            in
                given (u: Unit) -> all(a))
            |> async
            |> runOne, i
            |> tx
            |> pairOf(st)
            |> async
            |> runPair, st(Unit), all(xs)]))

let recursive total i acc =
    if i == 0
    then acc
    else
        total(i - 1)(acc + Ashes.Text.byteLength(go(i)))

Ashes.IO.print(go(0) + "#" + go(1) + "#" + Ashes.Text.fromInt(total(60)(0)))
