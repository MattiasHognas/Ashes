// expect: used! p84 p85 1000 | p86 p87 1000
// A record a call returned, passed straight to a curry stage whose result a let binds: the stage
// keeps it in an arena environment; the let's scope releases it after the stage result is applied
// twice, the second time after 1,000 further allocations.
// Beside a used declining thunk.
let thunk f x =
    given (_u) -> f(x)

let usedThunk =
    thunk(given (s: Str) -> s + "!")("used")

let shownThunk = Ashes.IO.write(usedThunk(0) + " ")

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

let run n =
    (let f =
        n + 40
        |> fresh
        |> rtOf
        |> emitAdd("p")
    in
        let a = f(1)
        in
            let junk = churn(1000)([])
            in
                a + " " + f(2) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

Ashes.IO.print(run(1) + " | " + run(2))
