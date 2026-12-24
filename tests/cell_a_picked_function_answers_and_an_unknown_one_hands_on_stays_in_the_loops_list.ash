// expect: used! 6t:a6;5t:a5;4t:a4;3t:a3;2t:a2;1t:a1;0t:a0 | 4t:a4;f;2t:a2;f;0t:a0 | 1999t:a1999 1000
// A loop calls the function it was given and conses onto its list what another function answers of
// that value: the value itself. The value is a cell of a type with a function field, and the loop
// knows neither function, so nothing tells it that the answer is the cell. Each cell lives as long
// as the list, past the rounds after it, and a state replaced each round is released.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

type R =
    | Name(Str)
    | Two(Str, List(Str))
    | Fn(Int -> Int)

let show a =
    match a with
        | Name(s) -> s
        | Fn(f) -> "f"
        | Two(s, js) -> s + ":" + Ashes.Text.join(",")(js)

let own n =
    (let r = Two(Ashes.Text.fromInt(n) + "t")(["a" + Ashes.Text.fromInt(n)])
    in
        let f =
            given (v) -> r
        in f(0))

let keepArg r n = r

let recursive collectOwn (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        collectOwn(i + 1)(n)(keepArg(own(i))(i % 13) :: acc)

let ownOrFn n =
    if n % 2 == 1
    then
        Fn(given (x) -> x + n)
    else own(n)

let recursive collect make (i: Int) (n: Int) acc =
    if i == n
    then acc
    else
        collect(make)(i + 1)(n)(keepArg(make(i))(i % 13) :: acc)

let all vs =
    vs
    |> Ashes.Collection.List.map(show)
    |> Ashes.Text.join(";")

let xs = collectOwn(0)(7)([])

let ys = collect(ownOrFn)(0)(5)([])

let recursive last make (i: Int) (n: Int) state =
    if i == n
    then state
    else
        i % 13
        |> keepArg(make(i))
        |> last(make)(i + 1)(n)

let recursive churn (n: Int) acc =
    if n == 0
    then acc
    else churn(n - 1)(Ashes.Text.fromInt(n) :: acc)

let z = last(ownOrFn)(0)(2000)(Name("none"))

let w = last(own)(0)(2000)(Name("none"))

let junk = churn(1000)([])

Ashes.IO.print(usedThunk(0) + " " + all(xs) + " | " + all(ys) + " | " + show(w) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
