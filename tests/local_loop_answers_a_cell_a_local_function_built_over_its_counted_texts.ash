// expect: Stray3Gr34Stray2Gr24Stray1Gr14 Stray3-Gr34Stray2-Gr24Stray1-Gr14 Stray3Gr34Stray2Gr24Stray1Gr14 outside GreetGr1
type Err =
    | Conflict(Str, Str)
    | Outside(Str, Str)

let wrapOf (n: Int) =
    (let mark = Ashes.Text.fromInt(n)
    in
        let missing (namespace: Str) (name: Str) =
            if name == namespace + mark
            then None
            else
                namespace
                |> Outside(name)
                |> Some
        in
            let missingNames (namespace: Str) (name: Str) =
                if name == namespace + mark
                then None
                else Some([name, namespace])
            in
                let missingPairs (namespace: Str) (name: Str) =
                    if name == namespace + mark
                    then None
                    else Some([(name, [namespace])])
                in
                    let recursive first (namespace: Str) (paths: List(Str)) =
                        match paths with
                            | [] -> None
                            | path :: rest ->
                                match missing(namespace)(path) with
                                    | Some(v) -> Some(v)
                                    | None -> first(namespace)(rest)
                    in
                        let recursive firstNames (namespace: Str) (paths: List(Str)) =
                            match paths with
                                | [] -> None
                                | path :: rest ->
                                    match missingNames(namespace)(path) with
                                        | Some(v) -> Some(v)
                                        | None -> firstNames(namespace)(rest)
                        in
                            let recursive firstPairs (namespace: Str) (paths: List(Str)) =
                                match paths with
                                    | [] -> None
                                    | path :: rest ->
                                        match missingPairs(namespace)(path) with
                                            | Some(v) -> Some(v)
                                            | None -> firstPairs(namespace)(rest)
                            in
                                let recursive churn (i: Int) (acc: List(Str)) =
                                    if i == 0
                                    then acc
                                    else churn(i - 1)(Ashes.Text.fromInt(i) + "junk" :: acc)
                                in
                                    let paths (i: Int) = ["Gr" + Ashes.Text.fromInt(i) + mark, "Stray" + Ashes.Text.fromInt(i), "Other"]
                                    in
                                        let used (text: Str) =
                                            text + Ashes.Text.fromInt([]
                                            |> churn(4)
                                            |> Ashes.Collection.List.length)
                                        in
                                            let recursive go (i: Int) (acc: Str) =
                                                if i == 0
                                                then acc
                                                else
                                                    let r =
                                                        i
                                                        |> paths
                                                        |> first("Gr" + Ashes.Text.fromInt(i))
                                                    in
                                                        let size = used("")
                                                        in
                                                            go(i - 1)(acc + (match r with
                                                                | Some(Outside(a, b)) -> a + b
                                                                | Some(Conflict(a, b)) -> b + a
                                                                | None -> "none") + size)
                                            in
                                                let recursive goNames (i: Int) (acc: Str) =
                                                    if i == 0
                                                    then acc
                                                    else
                                                        let r =
                                                            i
                                                            |> paths
                                                            |> firstNames("Gr" + Ashes.Text.fromInt(i))
                                                        in
                                                            let size = used("")
                                                            in
                                                                goNames(i - 1)(acc + (match r with
                                                                    | Some(v) -> Ashes.Text.join("-")(v)
                                                                    | None -> "none") + size)
                                                in
                                                    let recursive goPairs (i: Int) (acc: Str) =
                                                        if i == 0
                                                        then acc
                                                        else
                                                            let r =
                                                                i
                                                                |> paths
                                                                |> firstPairs("Gr" + Ashes.Text.fromInt(i))
                                                            in
                                                                let size = used("")
                                                                in
                                                                    goPairs(i - 1)(acc + (match r with
                                                                        | Some((a, b :: _) :: _) -> a + b
                                                                        | _ -> "none") + size)
                                                    in go(3)("") + " " + goNames(3)("") + " " + goPairs(3)(""))

let checkedOf (n: Int) =
    (let validate namespace name =
        if name == namespace
        then Ok(Unit)
        else
            namespace
            |> Outside(name)
            |> Error
    in
        let recursive all namespace paths =
            match paths with
                | [] -> Ok(Unit)
                | path :: rest ->
                    match validate(namespace)(path) with
                        | Error(error) -> Error(error)
                        | Ok(Unit) -> all(namespace)(rest)
        in
            let describe (r: Result(Err, Unit)) =
                match r with
                    | Error(Outside(a, b)) -> "outside " + a + b
                    | Error(Conflict(a, b)) -> "conflict " + b + a
                    | Ok(Unit) -> "ok"
            in
                ["Greet", "Stray"]
                |> all("Gr" + Ashes.Text.fromInt(n))
                |> describe)

Ashes.IO.print(wrapOf(1) + " " + checkedOf(1))
