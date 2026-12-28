// expect: 7700 26700
// Closures sharing two functions they captured directly, behind a record, a constructor, a tuple and
// a list, and through a function that calls itself: each is copied once, and released with the last
// closure holding it.
type Holder =
    | name: Str
    | go: Int -> Int

type Choice =
    | One(Int -> Int)
    | Two(Int -> Int, Str)

let run (seed: Int) =
    (let pad = Ashes.Text.fromInt(seed) + "pad"
    in
        let a (x: Int) = x + Ashes.Text.byteLength(pad)
        in
            let b (x: Int) = a(x) + a(x + 1)
            in
                let h = Holder(name = pad + "h", go = b)
                in
                    let c = Two(a)(pad + "c")
                    in
                        let t = (a, b, pad)
                        in
                            let fs =
                                [a, b, given (x: Int) -> a(x) + b(x)]
                            in
                                let recursive walk (n: Int) (acc: Int) =
                                    if n <= 0
                                    then a(acc)
                                    else
                                        acc
                                        |> b
                                        |> walk(n - 1)
                                in
                                    let all (x: Int) =
                                        match (c, t, fs) with
                                            | (Two(f, s), (g, k, u), m :: _) -> f(x) + g(x) + k(x) + m(x) + h.go(x) + Ashes.Text.byteLength(s + u + h.name) + walk(3)(x)
                                            | (One(f), _, _) -> f(x)
                                            | _ -> 0
                                    in
                                        let recursive keep (i: Int) (acc: List(Int -> Int)) =
                                            if i <= 0
                                            then acc
                                            else
                                                keep(i - 1)((given (x: Int) -> all(x) + walk(2)(x) + b(x) + i) :: acc)
                                        in
                                            let recursive total (gs: List(Int -> Int)) (acc: Int) =
                                                match gs with
                                                    | [] -> acc
                                                    | g :: rest -> total(rest)(acc + g(seed))
                                            in
                                                total(keep(40)([]))(0))

Ashes.IO.print(Ashes.Text.fromInt(run(1)) + " " + Ashes.Text.fromInt(run(22)))
