// expect: item77,item77,item77|item78,item78,item78|item79,item79,item79|item80,item80,item80|item4
// A function received as a parameter answers a value of the program, and the closure matched out of it is
// returned and released by the caller: the program's own closure is read again behind it.
type Cup =
    | Cup(Unit -> Str)
    | Empty

type Box =
    | Box(List(Unit -> Str))
    | Hollow

let tx i = "item" + Ashes.Text.fromInt(i)

let made i =
    (let s = tx(i)
    in
        given (u: Unit) -> s)

let answering value i st =
    if i == 0
    then value
    else st

let texts = [made(77)]

let pair = ([made(78)], "q")

let box = Box([made(1), made(79)])

let cup =
    80
    |> made
    |> Cup

let ofList run =
    match run(0)([]) with
        | f :: _ -> f
        | _ -> made(9)

let ofPair run =
    match run(0)(([], "z")) with
        | (f :: _, "q") -> f
        | _ -> made(9)

let ofBox run =
    match run(0)(Hollow) with
        | Box(_ :: f :: _) -> f
        | _ -> made(9)

let ofCup run =
    match run(0)(Empty) with
        | Cup(f) -> f
        | _ -> made(9)

let two take run = take(run)(Unit) + "," + take(run)(Unit)

let fresh i st = [made(i + 3), made(i + 4)]

let lastOfFresh run =
    match run(0)([]) with
        | _ :: f :: _ -> f
        | _ -> made(9)

let listed =
    match texts with
        | f :: _ -> f(Unit)
        | _ -> ""

let paired =
    match pair with
        | (f :: _, _) -> f(Unit)
        | _ -> ""

let boxed =
    match box with
        | Box(_ :: f :: _) -> f(Unit)
        | _ -> ""

let cupped =
    match cup with
        | Cup(f) -> f(Unit)
        | _ -> ""

Ashes.IO.print(two(ofList)(answering(texts)) + "," + listed + "|" + two(ofPair)(answering(pair)) + "," + paired + "|" + two(ofBox)(answering(box)) + "," + boxed + "|" + two(ofCup)(answering(cup)) + "," + cupped + "|" + lastOfFresh(fresh)(Unit))
