// expect: used! 1j6a6,b6,d6 2j7a7,b7,d7 44 1428 714 3j4a4,b4,d4 4j6a6,b6,d6 2000
type Item =
    | name: Str
    | tags: List(Str)

let num (n: Int) = Ashes.Text.fromInt(n)

let join xs = Ashes.Text.join(",")(xs)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let recursive items (xs: List(Item)) (n: Int) =
    match xs with
        | [] ->
            given (k: Int) -> num(k)
        | item :: tail ->
            if n == 0
            then
                given (k: Int) -> num(k) + item.name + join(item.tags)
            else items(tail)(n - 1)

let labels n = ["a" + num(n), "b" + num(n), "d" + num(n)]

let recursive lengths fs acc =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)))

let recursive keep mk n acc =
    if n == 0
    then acc
    else keep(mk)(n - 1)(mk(n) :: acc)

let make n = items([Item(name = "i" + num(n), tags = labels(n)), Item(name = "j" + num(n), tags = labels(n))])(1)

let past n = items([Item(name = "i" + num(n), tags = labels(n))])(7)

let app f x = f(x)

let twice f x =
    app(app(f))(x)

let held = make(4)

let either n =
    if n == 1
    then held
    else make(n)

let recursive go n acc =
    if n == 0
    then acc
    else
        go(n - 1)(app(app(make))(n) :: twice(either)(n) :: acc)

let far =
    app(app(make))(6)

let further =
    app(make
    |> app
    |> app)(7)

let same = [far, twice(either)(1), far, held]

let kept = go(50)([])

let generic =
    keep(app(make))(50)([])

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

let line =
    far(1) + " " + further(2) + " " + num(lengths(same)(0)) + " " + num(lengths(kept)(0)) + " " + num(lengths(generic)(0)) + " " + held(3) + " " + far(4) + " " + num(noise)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(usedThunk(0) + " " + line)
