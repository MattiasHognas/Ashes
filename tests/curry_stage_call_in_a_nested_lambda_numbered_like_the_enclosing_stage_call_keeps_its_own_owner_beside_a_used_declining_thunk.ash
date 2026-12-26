// expect: used! q2312:1005 q2316:1007
// A curry stage call inside a nested lambda whose argument is numbered like the argument of
// the enclosing let's own stage call: that let owns only what its own function noted, and
// releases neither the nested function's slot nor what the same slot holds here (the result).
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

let nameOf g = g(1)(2)

let run n =
    (let r =
        n
        |> fresh
        |> rtOf
    in
        let f =
            emitAdd(nameOf(given (u) ->
                let a1 = u + 1
                in
                    let a2 = a1 + 1
                    in
                        let a3 = a2 + 1
                        in
                            let a4 = a3 + 1
                            in
                                let a5 = a4 + 1
                                in
                                    let a6 = a5 + 1
                                    in
                                        let a7 = a6 + 1
                                        in
                                            let a8 = a7 + 1
                                            in
                                                let a9 = a8 + 1
                                                in
                                                    a9
                                                    |> fresh
                                                    |> rtOf
                                                    |> emitAdd("q")))(r)
        in
            let junk = churn(1000)([])
            in f(1) + ":" + Ashes.Text.fromInt(r.cmpFn + Ashes.Collection.List.length(junk)))

Ashes.IO.print(run(5) + " " + run(7))
