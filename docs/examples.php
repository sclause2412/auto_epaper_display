<?php
declare(strict_types=1);

const EXAMPLE_PALETTES = [
    1 => ['black'],
    2 => ['black', 'red'],
    3 => ['black', 'red', 'yellow'],
    6 => ['black', 'red', 'yellow', 'green', 'blue', 'orange'],
];

const EXAMPLE_COLORS = [
    'white' => 0xffffff,
    'black' => 0x000000,
    'red' => 0xff0000,
    'yellow' => 0xffff00,
    'green' => 0x00ff00,
    'blue' => 0x0000ff,
    'orange' => 0xff8000,
];

function createExampleImage(int $width, int $height): array
{
    $image = imagecreatetruecolor($width, $height);
    if ($image === false) {
        throw new RuntimeException("Could not create {$width}x{$height} image");
    }

    $colors = [];
    foreach (EXAMPLE_COLORS as $name => $rgb) {
        $colors[$name] = imagecolorallocate(
            $image,
            ($rgb >> 16) & 0xff,
            ($rgb >> 8) & 0xff,
            $rgb & 0xff
        );
    }
    imagefill($image, 0, 0, $colors['white']);

    return [$image, $colors];
}

function saveExampleImage(GdImage $image, string $path): void
{
    if (!imagepng($image, $path)) {
        throw new RuntimeException("Could not write PNG: {$path}");
    }
}

function drawCheckerboard(
    GdImage $image,
    array $colors,
    array $palette,
    int $size,
    int $width,
    int $height
): void
{
    $colorCount = count($palette);
    $tilesX = intdiv($width + $size - 1, $size);
    $tilesY = intdiv($height + $size - 1, $size);

    for ($tileY = 0; $tileY < $tilesY; $tileY++) {
        for ($tileX = 0; $tileX < $tilesX; $tileX++) {
            $diagonal = $tileX + $tileY;
            if (($diagonal % 2) === 0) {
                continue;
            }

            $colorIndex = intdiv($diagonal - 1, 2) % $colorCount;
            $x1 = $tileX * $size;
            $y1 = $tileY * $size;
            imagefilledrectangle(
                $image,
                $x1,
                $y1,
                min($width - 1, $x1 + $size - 1),
                min($height - 1, $y1 + $size - 1),
                $colors[$palette[$colorIndex]]
            );
        }
    }
}

function drawStripes(
    GdImage $image,
    array $colors,
    array $palette,
    int $stripeSize,
    int $width,
    int $height,
    bool $vertical
): void
{
    $length = $vertical ? $width : $height;
    $colorCount = count($palette);
    for ($offset = 0, $stripe = 0; $offset < $length; $offset += $stripeSize, $stripe++) {
        $colorIndex = $stripe % ($colorCount + 1);
        $color = $colorIndex === 0 ? $colors['white'] : $colors[$palette[$colorIndex - 1]];

        if ($vertical) {
            imagefilledrectangle(
                $image,
                $offset,
                0,
                min($width - 1, $offset + $stripeSize - 1),
                $height - 1,
                $color
            );
        } else {
            imagefilledrectangle(
                $image,
                0,
                $offset,
                $width - 1,
                min($height - 1, $offset + $stripeSize - 1),
                $color
            );
        }
    }
}

function scaledCoordinate(int $coordinate, int $extent): int
{
    return (int) round($coordinate * ($extent - 1) / 100);
}

function drawShapes(GdImage $image, array $colors, array $palette, int $width, int $height): void
{
    $operations = [
        ['ellipse', [7, 5, 33, 22]],
        ['ellipse', [14, 17, 28, 29]],
        ['polygon', [3, 39, 18, 22, 33, 39]],
        ['ellipse', [39, 12, 57, 28]],
        ['polygon', [58, 39, 73, 9, 88, 39]],
        ['polygon', [76, 43, 87, 22, 99, 43]],
        ['rectangle', [2, 46, 26, 64]],
        ['ellipse', [20, 55, 39, 71]],
        ['polygon', [34, 60, 50, 39, 68, 60]],
        ['rectangle', [63, 54, 82, 66]],
        ['ellipse', [73, 57, 99, 73]],
        ['ellipse', [4, 70, 18, 79]],
        ['rectangle', [28, 68, 42, 75]],
        ['ellipse', [47, 67, 59, 91]],
        ['polygon', [60, 88, 70, 64, 80, 88]],
        ['rectangle', [84, 82, 99, 97]],
        ['ellipse', [10, 87, 30, 99]],
        ['polygon', [31, 99, 43, 73, 55, 99]],
        ['ellipse', [53, 87, 70, 99]],
        ['rectangle', [0, 95, 18, 99]],
        ['polygon', [77, 99, 88, 75, 99, 99]],
    ];

    foreach ($operations as $index => [$type, $coordinates]) {
        $color = $colors[$palette[$index % count($palette)]];
        $scaled = [];
        for ($position = 0; $position < count($coordinates); $position += 2) {
            $scaled[] = scaledCoordinate($coordinates[$position], $width);
            $scaled[] = scaledCoordinate($coordinates[$position + 1], $height);
        }

        if ($type === 'ellipse') {
            imagefilledellipse(
                $image,
                $scaled[0] + intdiv($scaled[2] - $scaled[0], 2),
                $scaled[1] + intdiv($scaled[3] - $scaled[1], 2),
                max(1, $scaled[2] - $scaled[0]),
                max(1, $scaled[3] - $scaled[1]),
                $color
            );
        } elseif ($type === 'rectangle') {
            imagefilledrectangle($image, $scaled[0], $scaled[1], $scaled[2], $scaled[3], $color);
        } else {
            imagefilledpolygon($image, $scaled, intdiv(count($scaled), 2), $color);
        }
    }
}

function generateExamples(string $outputDirectory): int
{
    if (!extension_loaded('gd')) {
        throw new RuntimeException('The GD extension is required');
    }
    if (!is_dir($outputDirectory) && !mkdir($outputDirectory, 0777, true) && !is_dir($outputDirectory)) {
        throw new RuntimeException("Could not create output directory: {$outputDirectory}");
    }

    $count = 0;
    foreach ([[100, 100], [800, 480], [1920, 1080]] as [$width, $height]) {
        foreach (EXAMPLE_PALETTES as $colorCount => $palette) {
            $prefix = "{$width}x{$height}x{$colorCount}";

            foreach ($palette as $colorName) {
                [$image, $colors] = createExampleImage($width, $height);
                imagefill($image, 0, 0, $colors[$colorName]);
                $path = $outputDirectory . DIRECTORY_SEPARATOR . "{$prefix}_solid_{$colorName}.png";
                saveExampleImage($image, $path);
                imagedestroy($image);
                $count++;
            }

            foreach ([1, 5, 10] as $tileSize) {
                [$image, $colors] = createExampleImage($width, $height);
                drawCheckerboard($image, $colors, $palette, $tileSize, $width, $height);
                $path = $outputDirectory . DIRECTORY_SEPARATOR . "{$prefix}_checkerboard_{$tileSize}px.png";
                saveExampleImage($image, $path);
                imagedestroy($image);
                $count++;
            }

            [$image, $colors] = createExampleImage($width, $height);
            drawShapes($image, $colors, $palette, $width, $height);
            $path = $outputDirectory . DIRECTORY_SEPARATOR . "{$prefix}_shapes.png";
            saveExampleImage($image, $path);
            imagedestroy($image);
            $count++;

            foreach ([1, 5, 10] as $stripeSize) {
                foreach ([false, true] as $vertical) {
                    [$image, $colors] = createExampleImage($width, $height);
                    drawStripes($image, $colors, $palette, $stripeSize, $width, $height, $vertical);
                    $direction = $vertical ? 'vertical' : 'horizontal';
                    $path = $outputDirectory . DIRECTORY_SEPARATOR
                        . "{$prefix}_stripes_{$direction}_{$stripeSize}px.png";
                    saveExampleImage($image, $path);
                    imagedestroy($image);
                    $count++;
                }
            }
        }
    }

    return $count;
}

$outputDirectory = $argv[1] ?? __DIR__ . DIRECTORY_SEPARATOR . 'examples';
$generatedCount = generateExamples($outputDirectory);
printf("Generated %d example PNG files in %s\n", $generatedCount, $outputDirectory);
