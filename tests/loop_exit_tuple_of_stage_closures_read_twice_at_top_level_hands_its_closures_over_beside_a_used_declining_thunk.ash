// expect: used! p8 z203 1000p10
// A top-level tuple of the counted closures a loop's exit returns, read by two matches: the
// caller's copy takes the closures over from the exit's arena tuple.
type Rt =
    | cmpFn: Int
    | width: Int

let rtOf (runtime: Maybe(Rt)) =
    match runtime with
        | Some(defined) -> defined
        | None -> Ashes.IO.panic("no runtime")

let emitAdd (prefix: Str) (runtime: Rt) value = prefix + Ashes.Text.fromInt(runtime.cmpFn + value + runtime.width)

let recursive churn n acc =
    if n == 0
    then acc
    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)

let fresh n = Some(Rt(cmpFn = n, width = n + 1))

let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

let recursive pick n a b =
    if n == 0
    then (a, b)
    else
        let r =
            n
            |> fresh
            |> rtOf
        in
            let f = emitAdd("p")(r)
            in
                if n % 3 == 0
                then pick(n - 1)(f)(a)
                else pick(n - 1)(b)(a)

let t =
    50
    |> fresh
    |> rtOf
    |> emitAdd("y")
    |> pick(3)(100
    |> fresh
    |> rtOf
    |> emitAdd("z"))

let junk = churn(1000)([])

let h =
    match t with
        | (a, b) ->
            a(1) + " " + b(2) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk))

let h2 =
    match t with
        | (a, _) -> a(3)

Ashes.IO.print(h + h2)
