// expect: used! p6 p4 ; p3 p4 ; q6 q5 ; none p201 ; t6 | t6 p201 100
type Rt =
    | cmpFn: Int
    | width: Int

let wrapOf (m: Int) =
    (let thunk f x =
        given (_u) -> f(x)
    in
        let used =
            thunk(given (s: Str) -> s + "!")("used")
        in
            let add (prefix: Str) (runtime: Rt) value = prefix + Ashes.Text.fromInt(runtime.cmpFn + value + runtime.width + m - 1)
            in
                let recursive churn n acc =
                    if n == 0
                    then acc
                    else churn(n - 1)("c" + Ashes.Text.fromInt(n) :: acc)
                in
                    let fresh n = Rt(cmpFn = n, width = n + m)
                    in
                        let recursive over n best =
                            if n == 0
                            then best
                            else
                                let r = fresh(n)
                                in
                                    let f = add("p")(r)
                                    in
                                        let g =
                                            given (x) ->
                                                if x == 0
                                                then best(1)
                                                else f(x)
                                        in over(n - 1)(g)
                        in
                            let recursive bare n best =
                                if n == 0
                                then best
                                else
                                    let r = fresh(n)
                                    in
                                        r
                                        |> add("p")
                                        |> bare(n - 1)
                            in
                                let recursive two n a b =
                                    if n == 0
                                    then b
                                    else
                                        let r = fresh(n)
                                        in
                                            let f = add("q")(r)
                                            in two(n - 1)(f)(a)
                                in
                                    let recursive some n best =
                                        if n == 0
                                        then best
                                        else
                                            let r = fresh(n)
                                            in
                                                let f = add("t")(r)
                                                in some(n - 1)(Some(f))
                                    in
                                        let first =
                                            100
                                            |> fresh
                                            |> add("p")
                                        in
                                            let h = over(3)(first)
                                            in
                                                let i = bare(3)(first)
                                                in
                                                    let j = two(3)(first)(first)
                                                    in
                                                        let k = bare(0)(first)
                                                        in
                                                            let l = some(3)(None)
                                                            in
                                                                let junk = churn(100)([])
                                                                in
                                                                    let last u =
                                                                        match l with
                                                                            | Some(f) -> f(3)
                                                                            | None -> "none"
                                                                    in
                                                                        used(0) + " " + h(0) + " " + h(1) + " ; " + i(0) + " " + i(1) + " ; " + j(1) + " " + j(0) + " ; none " + k(0) + " ; " + last(0) + " | " + last(1) + " " + first(0) + " " + Ashes.Text.fromInt(Ashes.Collection.List.length(junk)))

1
|> wrapOf
|> Ashes.IO.print
