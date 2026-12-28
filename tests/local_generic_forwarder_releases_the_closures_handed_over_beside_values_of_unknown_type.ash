// expect: 13 40 1013 7 9 23v2 | 13 40 1013 7 9 27v3 | 3893
// A local generic function returns closures over its own lists beside a value of a type it does not
// know, and hands over a reference to each closure. A second generic function returns that call's
// tuple: it copies the tuple, and releases the references its copy does not need. The closures are
// called at once, kept in a loop's list, stand twice in one tuple, and are read after 1,000 further
// allocations.
let recursive build (n: Int) (acc: List(Str)) =
    if n == 0
    then acc
    else build(n - 1)("j" + Ashes.Text.fromInt(n) :: acc)

let recursive lengths (xs: List(Str)) (acc: Int) =
    match xs with
        | [] -> acc
        | x :: rest -> lengths(rest)(acc + Ashes.Text.byteLength(x))

let recursive noise (n: Int) (acc: Int) =
    if n == 0
    then acc
    else noise(n - 1)(acc + Ashes.Text.byteLength("n" + Ashes.Text.fromInt(n)))

let recursive sum fs (acc: Int) =
    match fs with
        | [] -> acc
        | f :: rest -> sum(rest)(acc + f(1))

let run (w: Int) =
    (let single (i: Int) (x: a) =
        let xs = build(i % 5 + 1)([])
        in
            (given (k: Int) -> lengths(xs)(k), x)
    in
        let double (i: Int) (x: a) (y: b) =
            let xs = build(i % 5 + 1)([])
            in
                let ys = build(i % 3 + 1)([])
                in
                    (given (k: Int) -> lengths(xs)(k), x, given (k: Int) -> lengths(ys)(k) + lengths(xs)(0), y)
        in
            let same (i: Int) (x: a) =
                let xs = build(i % 5 + 1)([])
                in
                    let f =
                        given (k: Int) -> lengths(xs)(k)
                    in (f, x, f)
            in
                let forward (x: a) = single(2)(x)
                in
                    let forwardBoth (x: a) (y: b) = double(2)(x)(y)
                    in
                        let forwardSame (x: a) = same(w)(x)
                        in
                            let recursive loop (i: Int) (kept: List(Int -> Int)) =
                                if i == 0
                                then kept
                                else
                                    match forwardBoth(i)("y") with
                                        | (f, _, g, _) ->
                                            loop(i - 1)(if i % 2 == 0
                                            then f :: kept
                                            else g :: kept)
                            in
                                let total k =
                                    0
                                    |> sum(loop(k)([]))
                                    |> Ashes.Text.fromInt
                                in
                                    let late = forward("late")
                                    in
                                        let noisy = noise(1000)(0)
                                        in
                                            match (late, forwardSame("v" + Ashes.Text.fromInt(w))) with
                                                | ((f, s), (g, v, h)) ->
                                                    total(1) + " " + total(4) + " " + total(101) + " " + Ashes.Text.fromInt(f(1)) + " " + Ashes.Text.fromInt(noisy - 3888 + Ashes.Text.byteLength(s)) + " " + Ashes.Text.fromInt(g(1) + h(2) + 8) + v)

Ashes.IO.print(run(2) + " | " + run(3) + " | " + Ashes.Text.fromInt(noise(1000)(0)))
