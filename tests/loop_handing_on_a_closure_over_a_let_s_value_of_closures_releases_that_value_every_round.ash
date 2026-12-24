// expect: 2 4 604 | 2 4 604 | 2 5 1096 | 2 4 604 | 3 5 605 | 2 4 404 | 2 3 3 || a a+t1 a+t3+t2+t1 | 304
// A loop's next closure reads a let's tuple, list, record or constructor holding the closure
// before it and one a call answers. The functions read a value of the function around them, so
// their closures are declined counted data: the loop's closure is an arena value, copied at the
// back edge with a reference of its own to the let's value. The exit answers the closure, or
// one over it; some rounds hand the closure on as it is; the let's value may hold no earlier one.
type Holder =
    | go: Int -> Int
    | tag: Str

type Pick =
    | Empty
    | Two(Int -> Int, Int -> Int)

let wrapOf (z: Int) =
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
                                                                    let recursive fresh (i: Int) (f: Int -> Int) =
                                                                        if i <= 0
                                                                        then f
                                                                        else
                                                                            let p =
                                                                                i % 5
                                                                                |> mk
                                                                                |> pair(mk(i))
                                                                            in
                                                                                fresh(i - 1)(given (x: Int) -> both(p)(x) - x)
                                                                    in
                                                                        let show loop =
                                                                            Ashes.Text.fromInt(loop(0)(mk(1))(1)) + " " + Ashes.Text.fromInt(loop(1)(mk(2))(1)) + " " + Ashes.Text.fromInt(loop(300)(mk(3))(1))
                                                                        in show(tuples) + " | " + show(lists) + " | " + show(records) + " | " + show(picks) + " | " + show(wrapped) + " | " + show(skipping) + " | " + show(fresh))

let textsOf (z: Int) =
    (let name (i: Int) = "t" + Ashes.Text.fromInt(i * z)
    in
        let adding (i: Int) =
            let t = name(i)
            in
                given (s: Str) -> s + "+" + t
        in
            let through p s =
                match p with
                    | (f, g) ->
                        s
                        |> f
                        |> g
            in
                let pair f g = (f, g)
                in
                    let recursive chain (i: Int) (f: Str -> Str) =
                        if i <= 0
                        then f
                        else
                            let p =
                                i
                                |> adding
                                |> pair(f)
                            in
                                chain(i - 1)(given (s: Str) -> through(p)(s))
                    in
                        let start =
                            given (s: Str) -> s + ""
                        in
                            let sized =
                                "a"
                                |> chain(60)(start)
                                |> Ashes.Text.byteLength
                            in chain(0)(start)("a") + " " + chain(1)(start)("a") + " " + chain(3)(start)("a") + " | " + Ashes.Text.fromInt(sized + 72))

Ashes.IO.print(wrapOf(1) + " || " + textsOf(1))
