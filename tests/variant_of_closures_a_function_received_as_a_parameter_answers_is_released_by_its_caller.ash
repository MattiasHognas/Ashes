// expect: t2,t2,t2t2,t2,t2,t0t2,t2,t2#h,h,hh,h,t9,hh,h,h#t77,t77,t77t77,t77,t77,t77t77,t77,t77#t77
// `let a = run(0)(3)(Hollow) in show(a)`, `run` a parameter: the call is lowered before anything says what it
// answers. The loop answers a counted variant, another function its argument, a third a value of the program.
type Box =
    | Box(List(Unit -> Str))
    | Hollow

let tx i = "t" + Ashes.Text.fromInt(i)

let made i =
    (let s = tx(i)
    in
        given (u: Unit) -> s)

let call (f: Unit -> Str) = f(Unit)

let show v =
    match v with
        | Box(fs) ->
            fs
            |> Ashes.Collection.List.map(call)
            |> Ashes.Text.join("+")
        | Hollow -> "h"

let recursive one i n st =
    if i == n
    then st
    else
        one(i + 1)(n)(if i % 3 == 1
        then st
        else Box(made(i) :: []))

let same i n st = st

let global = Box([made(77)])

let fixed i n (st: Box) = global

let row run =
    (let a = run(0)(3)(Hollow)
    in show(a))

let back run =
    (let a = run(0)(3)(Hollow)
    in a)

let both run =
    (let a = run(0)(3)(Hollow)
    in (a, show(a)))

let later run =
    (let a = run(0)(3)(Hollow)
    in
        given (u: Unit) -> show(a))

let opened run =
    match run(0)(3)(Hollow) with
        | Box(f :: _) -> f
        | _ -> made(9)

let twice run =
    (let a = run(0)(3)(Hollow)
    in
        let b = run(0)(1)(a)
        in show(b) + show(a))

let nested run =
    (let a =
        Hollow
        |> run(0)(4)
        |> run(0)(3)
    in show(a))

let direct run =
    Hollow
    |> run(0)(3)
    |> show

let first p =
    match p with
        | (a, b) -> show(a) + b

let each run =
    [row(run), run
    |> back
    |> show, run
    |> both
    |> first, later(run)(Unit), opened(run)(Unit), twice(run), nested(run), direct(run)] |> Ashes.Text.join(",")

Ashes.IO.print(each(one) + "#" + each(same) + "#" + each(fixed) + "#" + show(global))
