// expect: used! 1036 1042
// A curry stage call inside a nested lambda, in a let recursive nested in a function, whose
// argument is numbered like the argument of the enclosing let's own stage call: that let owns
// only what its own function noted, and does not release the nested lambda's slot number here.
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
    (let recursive count k acc =
        if k == 0
        then acc
        else
            let r =
                k + n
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
                                                            let a10 = a9 + 1
                                                            in
                                                                let a11 = a10 + 1
                                                                in
                                                                    a11 - 0
                                                                    |> fresh
                                                                    |> rtOf
                                                                    |> emitAdd("q")))(r)
                in
                    count(k - 1)(acc + Ashes.Text.byteLength(f(1)) + r.cmpFn)
    in
        let total = count(3)(0)
        in
            let junk = churn(1000)([])
            in Ashes.Text.fromInt(total + Ashes.Collection.List.length(junk)))

Ashes.IO.print(run(5) + " " + run(7))
