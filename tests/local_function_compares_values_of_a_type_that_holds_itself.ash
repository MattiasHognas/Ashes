// expect: y n y n 2:a1 none ab
// Local functions compare and show values of types that hold themselves, whose methods are derived.
// Each is read at one type only and is lowered at that type; the derived method meets its own type
// in a part of the value and calls itself there. One has annotated parameters, one captures a
// text, one is called by a recursive local function.
type Sem =
    | SemInt
    | SemList(Sem)
    deriving {Eq}

type Tree =
    | Leaf(Str)
    | Node(List(Tree))
    deriving {Eq}

let program (n: Int) =
    (let tag = "a" + Ashes.Text.fromInt(n)
    in
        let same a b = a == b
        in
            let sameTree (a: Tree) (b: Tree) = a == b
            in
                let matched formal actual found =
                    if formal == actual && tag != ""
                    then Some(found + 1)
                    else None
                in
                    let recursive walk formals actuals found =
                        match actuals with
                            | [] -> Some(found)
                            | actual :: rest ->
                                match formals with
                                    | formal :: others ->
                                        match matched(formal)(actual)(found) with
                                            | None -> None
                                            | Some(next) -> walk(others)(rest)(next)
                                    | [] -> None
                    in
                        let shown result =
                            match result with
                                | Some(count) -> Ashes.Text.fromInt(count) + ":" + tag
                                | None -> "none"
                        in
                            let yes b =
                                if b
                                then "y"
                                else "n"
                            in
                                let one = SemList(SemList(SemInt))
                                in
                                    let tree = Node([Leaf("a"), Node([Leaf(tag)])])
                                    in
                                        Ashes.Text.join(" ")([SemList(SemList(SemInt))
                                        |> same(one)
                                        |> yes, SemList(SemInt)
                                        |> same(one)
                                        |> yes, Node([Leaf("a"), Node([Leaf("a1")])])
                                        |> sameTree(tree)
                                        |> yes, Node([Leaf("a"), Node([])])
                                        |> sameTree(tree)
                                        |> yes, 0
                                        |> walk([one, SemInt])([one, SemInt])
                                        |> shown, 0
                                        |> walk([one, SemInt])([one, one])
                                        |> shown, "ab"]))

1
|> program
|> Ashes.IO.print
