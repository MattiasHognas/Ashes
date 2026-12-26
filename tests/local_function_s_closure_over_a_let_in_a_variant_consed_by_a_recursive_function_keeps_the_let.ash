// expect: s3!,s2!,s1!,|s3!,s2!,s1!,|s3!,s2!,s1!,|s3!s3,s2!s2,s1!s1,|s3!s3!,s2!s2!,s1!s1!,|e3,s2!,e1,|s3!,s2!,s1!,|s3,s2,s1,
type Held =
    | go: Unit -> Str
    | text: Str

type Pick =
    | One(Unit -> Str)
    | Two(Unit -> Str, Unit -> Str)
    | Nothing

let wrapOf (n: Int) (mark: Str) =
    (let mk (t: Str) =
        given (u: Unit) -> t + mark
    in
        let str (n: Int) = "s" + Ashes.Text.fromInt(n)
        in
            let recursive somes (n: Int) =
                if n <= 0
                then []
                else
                    (let t = str(n)
                    in
                        t
                        |> mk
                        |> Some) :: somes(n - 1)
            in
                let recursive nested (n: Int) =
                    if n <= 0
                    then []
                    else
                        (let t = str(n)
                        in
                            t
                            |> mk
                            |> Some
                            |> Some) :: nested(n - 1)
                in
                    let recursive ones (n: Int) =
                        if n <= 0
                        then []
                        else
                            (let t = str(n)
                            in
                                t
                                |> mk
                                |> One) :: ones(n - 1)
                    in
                        let recursive helds (n: Int) =
                            if n <= 0
                            then []
                            else
                                (let t = str(n)
                                in Held(go = mk(t), text = t)) :: helds(n - 1)
                        in
                            let recursive twos (n: Int) =
                                if n <= 0
                                then []
                                else
                                    (let t = str(n)
                                    in
                                        t
                                        |> mk
                                        |> Two(mk(t))) :: twos(n - 1)
                            in
                                let recursive results (n: Int) =
                                    if n <= 0
                                    then []
                                    else
                                        (let t = str(n)
                                        in
                                            if n % 2 == 0
                                            then
                                                t
                                                |> mk
                                                |> Ok
                                            else Error("e" + Ashes.Text.fromInt(n))) :: results(n - 1)
                                in
                                    let recursive under (n: Int) =
                                        if n <= 0
                                        then []
                                        else
                                            (let t = str(n)
                                            in
                                                let f = mk(t)
                                                in Some(f)) :: under(n - 1)
                                    in
                                        let recursive plain (n: Int) =
                                            if n <= 0
                                            then []
                                            else
                                                (let t = str(n)
                                                in Some(t)) :: plain(n - 1)
                                        in
                                            let recursive run fs (acc: Str) =
                                                match fs with
                                                    | [] -> acc
                                                    | Some(f) :: rest -> run(rest)(acc + f(Unit) + ",")
                                                    | None :: rest -> run(rest)(acc + "-,")
                                            in
                                                let recursive runNested fs (acc: Str) =
                                                    match fs with
                                                        | [] -> acc
                                                        | Some(Some(f)) :: rest -> runNested(rest)(acc + f(Unit) + ",")
                                                        | _ :: rest -> runNested(rest)(acc + "-,")
                                                in
                                                    let recursive runPicks fs (acc: Str) =
                                                        match fs with
                                                            | [] -> acc
                                                            | One(f) :: rest -> runPicks(rest)(acc + f(Unit) + ",")
                                                            | Two(f, g) :: rest -> runPicks(rest)(acc + f(Unit) + g(Unit) + ",")
                                                            | Nothing :: rest -> runPicks(rest)(acc)
                                                    in
                                                        let recursive runHelds (fs: List(Held)) (acc: Str) =
                                                            match fs with
                                                                | [] -> acc
                                                                | h :: rest -> runHelds(rest)(acc + h.go(Unit) + h.text + ",")
                                                        in
                                                            let recursive runResults fs (acc: Str) =
                                                                match fs with
                                                                    | [] -> acc
                                                                    | Ok(f) :: rest -> runResults(rest)(acc + f(Unit) + ",")
                                                                    | Error(e) :: rest -> runResults(rest)(acc + e + ",")
                                                            in
                                                                let recursive joined (fs: List(Maybe(Str))) (acc: Str) =
                                                                    match fs with
                                                                        | Some(t) :: rest -> joined(rest)(acc + t + ",")
                                                                        | _ -> acc
                                                                in
                                                                    run(somes(n))("") + "|" + runNested(nested(n))("") + "|" + runPicks(ones(n))("") + "|" + runHelds(helds(n))("") + "|" + runPicks(twos(n))("") + "|" + runResults(results(n))("") + "|" + run(under(n))("") + "|" + joined(plain(n))(""))

"!"
|> wrapOf(3)
|> Ashes.IO.print
