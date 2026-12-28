// expect: used! 1j5a5,b5,d5 11 22 1449 264 20 3j4a4,b4,d4 4j5a5,b5,d5 2000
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

let held = make(4)

let either n =
    if n == 1
    then held
    else make(n)

let once = app(make)(5)

let twice = [once, once]

let kept = keep(make)(99)([])

let mixed = keep(either)(20)([])

let short = keep(past)(20)([])

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

let line =
    once(1) + " " + num(2
    |> either(3)
    |> Ashes.Text.byteLength) + " " + num(lengths(twice)(0)) + " " + num(lengths(kept)(0)) + " " + num(lengths(mixed)(0)) + " " + num(lengths(short)(0)) + " " + held(3) + " " + once(4) + " " + num(noise)

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

Ashes.IO.print(usedThunk(0) + " " + line)
