// expect: used! p8 1004
// A top-level let choosing between two loops, each handed a curry stage over a call result: only
// the taken branch stored its argument, and the let releases only that one (the other slot is
// empty), after the chosen closure is called past further allocations.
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

let recursive pick n (st: (Int -> Str, Int)) =
    if n == 0
    then st
    else
        let r =
            n
            |> fresh
            |> rtOf
        in
            let f = emitAdd("p")(r)
            in
                match st with
                    | (best, k) ->
                        pick(n - 1)((if n % 3 == 0
                        then f
                        else best, k + 1))

let h =
    if Ashes.Collection.List.length(churn(3)([])) == 3
    then
        pick(4)((100
        |> fresh
        |> rtOf
        |> emitAdd("z"), 0))
    else
        pick(2)((9
        |> fresh
        |> rtOf
        |> emitAdd("y"), 0))

let junk = churn(1000)([])

Ashes.IO.print(match h with
    | (g, c) -> g(1) + " " + Ashes.Text.fromInt(c + Ashes.Collection.List.length(junk)))
