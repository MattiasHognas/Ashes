// expect: t9.t10940t9.t109|t9.t10940t9.t109|t9.t10940t9.t109|t0t5.t10540t0t5.t105|t5.t10540t5.t105|t0t9.t10940t0t9.t109|t5.t105#t12.t11240t12.t112|t8.t10840t8.t108|40|no|t8.t10840t8.t108|t3t12.t11240t3t12.t112|t8.t108#7176
let tx i = "t" + Ashes.Text.fromInt(i)

let cl s =
    given (u: Unit) -> s

let mk i =
    i
    |> tx
    |> cl

let mks i = [mk(i), mk(i + 100)]

type Bx =
    | Bx(Unit -> Str, List(Unit -> Str))
    | No

let recursive noise n acc =
    if n == 0
    then acc
    else noise(n - 1)("n" + Ashes.Text.fromInt(n) :: acc)

let all xs =
    xs
    |> Ashes.Collection.List.map(given (f) -> f(Unit))
    |> Ashes.Text.join(".")

let twice s =
    (let k =
        []
        |> noise(40)
        |> Ashes.Collection.List.length
    in s(Unit) + Ashes.Text.fromInt(k) + s(Unit))

let runAll t =
    match Ashes.Task.run(t) with
        | Ok(xs) ->
            twice(given (u: Unit) -> all(xs))
        | Error(_) -> "e"

let runBox t =
    match Ashes.Task.run(t) with
        | Ok(Bx(f, xs)) ->
            twice(given (u: Unit) -> f(Unit) + all(xs))
        | Ok(No) -> "no"
        | Error(_) -> "e"

let runPair t =
    match Ashes.Task.run(t) with
        | Ok((f, xs)) ->
            twice(given (u: Unit) -> f(Unit) + all(xs))
        | Error(_) -> "e"

let last i =
    (let ys = mks(i + 9)
    in async(ys))

let chosen i xs =
    (let ys = mks(i + 9)
    in
        async(if i % 2 == 0
        then ys
        else xs))

let kept i =
    (let ys = mks(i + 9)
    in
        async(if i % 2 == 0
        then ys
        else []))

let boxed i (st: Unit -> Str) (xs: List(Unit -> Str)) =
    (let b =
        if i % 4 == 3
        then No
        else Bx(st)(xs)
    in async(b))

let taken i (st: Unit -> Str) (xs: List(Unit -> Str)) =
    (let b =
        if i % 4 == 3
        then No
        else Bx(st)(xs)
    in
        async(match b with
            | Bx(_, r) -> r
            | No -> xs))

let paired i =
    (let ys = mks(i + 9)
    in
        let f = mk(i)
        in async((f, ys)))

let go i =
    (let st = mk(i)
    in
        let xs = mks(i + 5)
        in
            Ashes.Text.join("|")([i
            |> last
            |> runAll, xs
            |> chosen(i)
            |> runAll, i
            |> kept
            |> runAll, xs
            |> boxed(i)(st)
            |> runBox, xs
            |> taken(i)(st)
            |> runAll, i
            |> paired
            |> runPair, all(xs)]))

let recursive total i acc =
    if i == 0
    then acc
    else
        total(i - 1)(acc + Ashes.Text.byteLength(go(i)))

Ashes.IO.print(go(0) + "#" + go(3) + "#" + Ashes.Text.fromInt(total(60)(0)))
