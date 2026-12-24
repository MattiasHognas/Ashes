// expect: 2 4 604 | 2 4 604 | 2 5 1096 | 2 4 604 | 3 5 605 | 2 4 404 | 2 6 1054
// A loop's next closure reads a let's tuple, list, record or constructor holding the closure
// before it and one a call answers. The program declares a capability, so no local function is
// made a top-level one: the loop's closure is an arena value, copied at the back edge with a
// reference of its own to the let's value, and the let's own reference goes with its round.
// The exit answers the closure, or one over it; some rounds hand the closure on as it is; the
// closure reads two such values.
capability Ask =
    | ask : Int -> Int

type Holder =
    | go: Int -> Int
    | tag: Str

type Pick =
    | Empty
    | Two(Int -> Int, Int -> Int)

let shown (z: Int) =
    (let recursive build (i: Int) (acc: List(Int)) =
        if i <= 0
        then acc
        else build(i - 1)(i :: acc)
    in
        let mk (n: Int) =
            let xs = build(n)([])
            in
                given (x: Int) -> x + Ashes.Collection.List.length(xs) + z - 1
        in
            let both p x =
                match p with
                    | (f, g) -> f(x) + g(x)
            in
                let pair f g = (f, g)
                in
                    let two f g = [f, g]
                    in
                        let overList fs x =
                            match fs with
                                | f :: g :: _ -> f(x) + g(x)
                                | _ -> 0
                        in
                            let holder (f: Int -> Int) (i: Int) = Holder(go = f, tag = "t" + Ashes.Text.fromInt(i))
                            in
                                let overHolder (h: Holder) (x: Int) = h.go(x) + Ashes.Text.byteLength(h.tag)
                                in
                                    let pick f g = Two(f)(g)
                                    in
                                        let overPick p x =
                                            match p with
                                                | Two(f, g) -> f(x) + g(x)
                                                | Empty -> 0
                                        in
                                            let recursive tuples (i: Int) (f: Int -> Int) =
                                                if i <= 0
                                                then f
                                                else
                                                    let p =
                                                        i % 5
                                                        |> mk
                                                        |> pair(f)
                                                    in
                                                        tuples(i - 1)(given (x: Int) -> both(p)(x) - x)
                                            in
                                                let recursive lists (i: Int) (f: Int -> Int) =
                                                    if i <= 0
                                                    then f
                                                    else
                                                        let p =
                                                            i % 5
                                                            |> mk
                                                            |> two(f)
                                                        in
                                                            lists(i - 1)(given (x: Int) -> overList(p)(x) - x)
                                                in
                                                    let recursive records (i: Int) (f: Int -> Int) =
                                                        if i <= 0
                                                        then f
                                                        else
                                                            let p = holder(f)(i)
                                                            in
                                                                records(i - 1)(given (x: Int) -> overHolder(p)(x))
                                                    in
                                                        let recursive picks (i: Int) (f: Int -> Int) =
                                                            if i <= 0
                                                            then f
                                                            else
                                                                let p =
                                                                    i % 5
                                                                    |> mk
                                                                    |> pick(f)
                                                                in
                                                                    picks(i - 1)(given (x: Int) -> overPick(p)(x) - x)
                                                        in
                                                            let recursive wrapped (i: Int) (f: Int -> Int) =
                                                                if i <= 0
                                                                then
                                                                    given (x: Int) -> f(x) + 1
                                                                else
                                                                    let p =
                                                                        i % 5
                                                                        |> mk
                                                                        |> pair(f)
                                                                    in
                                                                        wrapped(i - 1)(given (x: Int) -> both(p)(x) - x)
                                                            in
                                                                let recursive skipping (i: Int) (f: Int -> Int) =
                                                                    if i <= 0
                                                                    then f
                                                                    else
                                                                        let p =
                                                                            i % 5
                                                                            |> mk
                                                                            |> pair(f)
                                                                        in
                                                                            if i % 3 == 0
                                                                            then skipping(i - 1)(f)
                                                                            else
                                                                                skipping(i - 1)(given (x: Int) -> both(p)(x) - x)
                                                                in
                                                                    let recursive twice (i: Int) (f: Int -> Int) =
                                                                        if i <= 0
                                                                        then f
                                                                        else
                                                                            let p =
                                                                                i % 5
                                                                                |> mk
                                                                                |> pair(f)
                                                                            in
                                                                                let q =
                                                                                    i % 2
                                                                                    |> mk
                                                                                    |> two(mk(i % 3))
                                                                                in
                                                                                    twice(i - 1)(given (x: Int) -> both(p)(x) + overList(q)(x) - x - x - x)
                                                                    in
                                                                        let show loop =
                                                                            Ashes.Text.fromInt(loop(0)(mk(1))(1)) + " " + Ashes.Text.fromInt(loop(1)(mk(2))(1)) + " " + Ashes.Text.fromInt(loop(300)(mk(3))(1))
                                                                        in show(tuples) + " | " + show(lists) + " | " + show(records) + " | " + show(picks) + " | " + show(wrapped) + " | " + show(skipping) + " | " + show(twice))

1
|> shown
|> Ashes.IO.print
