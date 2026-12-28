// expect: used! t7 10 t7 t710 10 10t7 551 395 5 2000
// The thunk's closures are kept in a list that is read later, so their type stays out of counted data.
let num (n: Int) = Ashes.Text.fromInt(n)

let fns n =
    [given (k: Int) -> num(k) + num(n), given (k: Int) -> num(n + k), given (k: Int) -> "t" + num(n)]

let recursive lengths fs acc =
    match fs with
        | [] -> acc
        | f :: tail ->
            lengths(tail)(acc + Ashes.Text.byteLength(f(1)))

let recursive lastFn best (fs: List(Int -> Str)) =
    match fs with
        | [] -> best
        | f :: tail -> lastFn(f)(tail)

let recursive upTo best (fs: List(Int -> Str)) (n: Int) =
    match fs with
        | [] -> best
        | f :: tail ->
            if n == 0
            then f
            else
                if n == 50
                then
                    given (k: Int) -> best(k) + f(k)
                else
                    if n > 50
                    then upTo(best)(tail)(n - 1)
                    else upTo(f)(tail)(n - 1)

let recursive lastTwo newest older (fs: List(Int -> Str)) (joined: Bool) =
    match fs with
        | [] ->
            if joined
            then
                given (k: Int) -> newest(k) + older(k)
            else older
        | f :: tail -> lastTwo(f)(newest)(tail)(joined)

let start =
    given (k: Int) -> "z" + num(k)

let recursive go n acc =
    if n == 0
    then acc
    else
        go(n - 1)(lastFn(start)(fns(n)) :: upTo(start)(fns(n))(n - n / 4 * 4) :: upTo(given (k: Int) -> num(n))(fns(n))(51) :: acc)

let recursive goTwo n acc =
    if n == 0
    then acc
    else
        goTwo(n - 1)(lastTwo(start)(start)(fns(n))(true) :: lastTwo(start)(start)(fns(n))(false) :: acc)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + num(n) :: acc)

let shared = fns(7)

let base = lastFn(start)(shared)

let second = upTo(base)(shared)(1)

let none = lastFn(base)([])

let both = lastTwo(base)(second)([])(true)

let older = lastTwo(base)(second)([])(false)

let one = lastTwo(base)(second)([second])(true)

let kept = go(60)([])

let keptTwo = goTwo(60)([])

let noise =
    []
    |> churn(2000)
    |> Ashes.Collection.List.length

let line =
    base(3) + " " + second(3) + " " + none(3) + " " + both(3) + " " + older(3) + " " + one(3) + " " + num(lengths(kept)(0)) + " " + num(lengths(keptTwo)(0)) + " " + num(lengths(shared)(0)) + " " + num(noise)

let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedThunk =
    match storedThunks with
        | first :: _ -> first
        | [] ->
            thunk(given (s: Str) -> s + "?")("none")

Ashes.IO.print(usedThunk(0) + " " + line)
