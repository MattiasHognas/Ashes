// expect: used! p4 p6 1000
// A loop hands one stage closure to both its parameters on some back edges and replaces either on
// others: the shared owner is counted once per parameter holding it and released when the last
// one lets it go; the closures returned are read after further allocations.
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
                then pick(n - 1)(a)(a)
                else
                    if n % 3 == 1
                    then pick(n - 1)(f)(b)
                    else pick(n - 1)(a)(f)

let h =
    match 50
    |> fresh
    |> rtOf
    |> emitAdd("y")
    |> pick(100000)(100
    |> fresh
    |> rtOf
    |> emitAdd("z")) with
        | (a, b) ->
            let junk = churn(1000)([])
            in
                a(1) + " " + b(1) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk))

Ashes.IO.print(h)
