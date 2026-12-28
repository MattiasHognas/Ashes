// expect: used! z206:1000 z208:1000 z210:1000 z212:1000 z200206:1000
// A function handing a curry stage over a call result to a callee inside a list literal: the
// let binding the callee's string result does not own the stage argument, so the function
// releases it at its end.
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

let firstOf (fs: List(Int -> Str)) =
    match fs with
        | f :: _ -> f(5)
        | [] -> "none"

let run k =
    (let s =
        firstOf([100 + k
        |> fresh
        |> rtOf
        |> emitAdd("z")])
    in
        let junk = churn(1000)([])
        in
            s + ":" + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(run(0) + " " + run(1) + " " + run(2) + " " + run(3) + " " + run(100000))
