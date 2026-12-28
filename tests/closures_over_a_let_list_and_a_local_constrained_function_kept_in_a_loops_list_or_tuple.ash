// expect: 1,12,123,1234, 12345/5 12/2 192 0
// A loop keeps closures over a list each round makes, in its list accumulator, in a tuple and in
// both arms of a choice. Each closure captures a local function with a trait requirement as well,
// which has no counted copy, so the closure stays in the arena. The lists live as long as the
// closures: they are applied after the loop and after further allocations.
let recursive build (i: Int) acc =
    if i <= 0
    then acc
    else build(i - 1)(Ashes.Text.fromInt(i) :: acc)

let program (n: Int) =
    (let pad = Ashes.Text.fromInt(n)
    in
        let recursive joined acc xs =
            match xs with
                | [] ->
                    if pad == ""
                    then acc + acc
                    else acc
                | x :: rest -> joined(acc + x)(rest)
        in
            let recursive listed (i: Int) (acc: List(Unit -> Str)) =
                if i <= 0
                then acc
                else
                    let xs = build(i)([])
                    in
                        listed(i - 1)((given (u: Unit) -> joined("")(xs)) :: acc)
            in
                let recursive paired (i: Int) (n: Int) (state: (Unit -> Str, Int)) =
                    if i > n
                    then state
                    else
                        let xs = build(i)([])
                        in
                            paired(i + 1)(n)((given (u: Unit) -> joined("")(xs), i))
                in
                    let recursive applied (fs: List(Unit -> Str)) (out: Str) =
                        match fs with
                            | [] -> out
                            | f :: rest -> applied(rest)(out + f(Unit) + ",")
                    in
                        let shown (state: (Unit -> Str, Int)) =
                            match state with
                                | (f, i) -> f(Unit) + "/" + Ashes.Text.fromInt(i)
                        in
                            let kept = listed(4)([])
                            in
                                let last =
                                    paired(1)(5)((given (u: Unit) -> "none", 0))
                                in
                                    let second =
                                        paired(1)(2)((given (u: Unit) -> "none", 0))
                                    in
                                        let junk = build(100)([])
                                        in
                                            applied(kept)("") + " " + shown(last) + " " + shown(second) + " " + Ashes.Text.fromInt(junk
                                            |> joined("")
                                            |> Ashes.Text.byteLength) + " " + Ashes.Text.fromInt(""
                                            |> applied(listed(0)([]))
                                            |> Ashes.Text.byteLength))

1
|> program
|> Ashes.IO.print
