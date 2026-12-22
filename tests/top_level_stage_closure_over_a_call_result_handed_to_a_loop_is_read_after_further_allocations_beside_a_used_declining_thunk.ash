// expect: used! z202 p4 1000
// Curry stage closures over a record a call returned, built in the program's top-level lets and handed
// to a loop that returns one of them: the records stay readable until the program's last call.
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

let recursive pick n best =
    if n == 0
    then best
    else
        let r =
            n
            |> fresh
            |> rtOf
        in
            let f = emitAdd("p")(r)
            in pick(n - 1)(f)

let h0 =
    100
    |> fresh
    |> rtOf
    |> emitAdd("z")
    |> pick(0)

let h3 =
    50
    |> fresh
    |> rtOf
    |> emitAdd("y")
    |> pick(3)

let junk = churn(1000)([])

Ashes.IO.print(h0(1) + " " + h3(1) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))
