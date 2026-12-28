// expect: r501 r11 r12 r11;b2a17 b27 b27;12000;r89 b2a19;1000;5
// The loop makes its closure over a let-bound record of the list it is on before it decides to go on,
// and returns the last one; `now` reads the rest of the list too. Loops of 0, 1, 2 and 100,000
// iterations, 1,000 loops of each called once, and two closures called again after 1,000 further
// allocations. A thunk kept in a list keeps the closures in the arena.
let thunk f x =
    given (_u) -> f(x)

let storedThunks =
    [thunk(given (s: Str) -> s + "!")("used"), thunk(given (s: Str) -> s + "?")("kept")]

let usedLength =
    match storedThunks with
        | t :: _ ->
            Unit
            |> t
            |> Ashes.Text.byteLength
        | [] -> 0

type Registry =
    | names: List(Str)

type Context =
    | registry: Registry
    | depth: Int

let num (n: Int) = Ashes.Text.fromInt(n)

let first (r: Registry) =
    match r.names with
        | [] -> "none"
        | x :: _ -> x

let recursive churn (n: Int) (acc: List(Str)) =
    if n == 0
    then Ashes.Collection.List.length(acc)
    else churn(n - 1)("filler" + num(n) :: acc)

let fresh (i: Int) = Registry(names = ["r" + num(i), "s" + num(i)])

let recursive early (registry: Registry) (i: Int) =
    (let context = Context(registry = registry, depth = i)
    in
        let g =
            given (k: Int) -> first(context.registry) + num(k + context.depth)
        in
            if i == 0
            then g
            else
                early(fresh(i))(i - 1))

let recursive now (registry: Registry) (f: Int -> Str) (i: Int) =
    (let context = Context(registry = registry, depth = i)
    in
        match registry.names with
            | [] -> f
            | _ :: rest ->
                let g =
                    given (k: Int) -> Ashes.Text.join(",")(rest) + first(context.registry) + num(k)
                in
                    if i == 0
                    then g
                    else now(Registry(names = rest))(g)(i - 1))

let ofNow (n: Int) =
    now(Registry(names = ["a" + num(1), "b" + num(2)]))(given (k: Int) -> "s" + num(k))(n)

let recursive repeat (n: Int) (acc: Int) =
    if n == 0
    then acc
    else
        repeat(n - 1)(acc + Ashes.Text.byteLength(early(fresh(5))(2)(77)) + Ashes.Text.byteLength(ofNow(1)(77)) + Ashes.Text.byteLength(ofNow(2)(77)))

let kept =
    early(fresh(8))(0)

let keptNow = ofNow(0)

let earlies =
    early(fresh(50))(0)(1) + " " + early(fresh(50))(1)(1) + " " + early(fresh(50))(2)(2) + " " + early(fresh(50))(100000)(1)

let nows = ofNow(0)(7) + " " + ofNow(1)(7) + " " + ofNow(2)(7)

let total = repeat(1000)(0)

let noise = churn(1000)([])

Ashes.IO.print(earlies + ";" + nows + ";" + num(total) + ";" + kept(9) + " " + keptNow(9) + ";" + num(noise) + ";" + num(usedLength))
